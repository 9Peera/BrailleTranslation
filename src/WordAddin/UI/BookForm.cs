using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// หนังสือ: makes a document a braille book — cover page, contents, volumes, transcriber's notes and who
    /// produced it. Word keeps these inside the document, so each book has its own.
    /// </summary>
    public sealed class BookForm : Form
    {
        private readonly CheckBox _cover = new CheckBox { Text = "มีหน้าปกทุกเล่ม (ชื่อเรื่อง ผู้แต่ง เล่มที่ ช่วงหน้า ผู้ผลิต) (&P)", AutoSize = true };
        private readonly CheckBox _contents = new CheckBox { Text = "มีสารบัญทุกเล่ม จากหัวเรื่อง (&C)", AutoSize = true };
        private readonly ComboBox _levels = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        private readonly ComboBox _volume = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        private readonly CheckBox _restart = new CheckBox { Text = "เลขหน้าเริ่ม 1 ใหม่ทุกเล่ม (&R)", AutoSize = true };
        private readonly TextBox _title = new TextBox { Width = 420 };
        private readonly TextBox _author = new TextBox { Width = 420 };
        private readonly TextBox _producer = new TextBox { Width = 420 };
        private readonly TextBox _transcriber = new TextBox { Width = 420 };
        private readonly TextBox _proofreader = new TextBox { Width = 420 };
        private readonly TextBox _year = new TextBox { Width = 120 };
        private readonly TextBox _note = new TextBox { Width = 420, Height = 90, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };

        public BookSettings Book { get; private set; }

        public BookForm(BookSettings book, string documentTitle)
        {
            Book = book.Clone();
            Text = "หนังสือ: ปก สารบัญ และการแบ่งเล่ม";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            _levels.Items.AddRange(new object[] { "หัวเรื่องระดับ 1 (บท)", "หัวเรื่องระดับ 1–2 (ค่าเริ่มต้น)", "หัวเรื่องระดับ 1–3" });
            foreach (var v in BookSettings.VolumeChoices)
                _volume.Items.Add(v == 0 ? "ไม่แบ่งเล่ม (แบ่งเองได้ด้วย [[เล่มใหม่]])" : string.Format("เล่มละประมาณ {0} หน้า (ตัดที่ต้นบท)", v));

            _cover.Checked = Book.Cover; _contents.Checked = Book.Contents; _restart.Checked = Book.RestartNumbers;
            _levels.SelectedIndex = Math.Max(0, Math.Min(2, Book.ContentsLevels - 1));
            int vi = Array.IndexOf(BookSettings.VolumeChoices, Book.VolumePages);
            if (vi < 0) { _volume.Items.Add(string.Format("เล่มละประมาณ {0} หน้า", Book.VolumePages)); vi = _volume.Items.Count - 1; }
            _volume.SelectedIndex = vi;
            _title.Text = Book.Title.Length > 0 ? Book.Title : (documentTitle ?? "");
            _author.Text = Book.Author; _producer.Text = Book.Producer; _transcriber.Text = Book.Transcriber;
            _proofreader.Text = Book.Proofreader; _year.Text = Book.Year; _note.Text = (Book.Note ?? "").Replace("\n", "\r\n");

            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            Row(t, "", _cover);
            Row(t, "", _contents);
            Row(t, "หัวเรื่องในสารบัญ (&L)", _levels);
            Row(t, "แบ่งเล่ม (&V)", _volume);
            Row(t, "", _restart);
            Row(t, "ชื่อเรื่อง (&T)", _title);
            Row(t, "ผู้แต่ง (&A)", _author);
            Row(t, "ผลิตโดย (หน่วยงาน) (&O)", _producer);
            Row(t, "ถอดอักษรเบรลล์โดย (&B)", _transcriber);
            Row(t, "ตรวจทานโดย (&K)", _proofreader);
            Row(t, "ปีที่ผลิต (&Y)", _year);
            Row(t, "หมายเหตุผู้ถอด (หน้าหลังปกเล่มแรก) (&N)", _note);
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = SystemColors.GrayText,
                Text = "หน้าปก สารบัญ และหมายเหตุ มีเลขหน้าแยก (ก1, ก2…) เลขหน้าเนื้อหาจึงไม่เปลี่ยน " +
                       "พิมพ์ [[หน้าใหม่]] หรือ [[เล่มใหม่]] ในเอกสารเพื่อขึ้นหน้าหรือเล่มใหม่ตรงจุดนั้น",
            };
            var ok = new Button { Text = "ตกลง", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "ยกเลิก", AutoSize = true, DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) => Collect();
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.Add(t); all.Controls.Add(help); all.Controls.Add(buttons);
            Controls.Add(all);
            AcceptButton = ok; CancelButton = cancel;
            _contents.CheckedChanged += (o, e) => _levels.Enabled = _contents.Checked;
            _levels.Enabled = _contents.Checked;
        }

        private void Collect()
        {
            Book.Cover = _cover.Checked; Book.Contents = _contents.Checked; Book.RestartNumbers = _restart.Checked;
            Book.ContentsLevels = _levels.SelectedIndex + 1;
            Book.VolumePages = _volume.SelectedIndex < BookSettings.VolumeChoices.Length ? BookSettings.VolumeChoices[_volume.SelectedIndex] : Book.VolumePages;
            Book.Title = _title.Text.Trim(); Book.Author = _author.Text.Trim(); Book.Producer = _producer.Text.Trim();
            Book.Transcriber = _transcriber.Text.Trim(); Book.Proofreader = _proofreader.Text.Trim(); Book.Year = _year.Text.Trim();
            Book.Note = _note.Text.Replace("\r", "").Trim();
        }

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            if (label.Length > 0)
            {
                t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 0) }, 0, t.RowCount);
                c.AccessibleName = label.Replace("(&", "(").Replace("&", "");
            }
            t.Controls.Add(c, 1, t.RowCount);
            t.RowCount++;
        }
    }
}
