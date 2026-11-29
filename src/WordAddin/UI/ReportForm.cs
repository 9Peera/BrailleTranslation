using System;
using System.Drawing;
using System.Windows.Forms;

namespace ThaiBraille.WordAddin.UI
{
    public enum ReportChannel { Email, GitHub }

    /// <summary>"แจ้งปัญหา": the user says what happened (a line is enough); everything else is attached automatically.</summary>
    public sealed class ReportForm : Form
    {
        private readonly TextBox _what = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Width = 460, Height = 110 };
        private readonly TextBox _contact = new TextBox { Width = 460 };
        private readonly CheckBox _attach = new CheckBox { Text = "แนบข้อความและอักษรเบรลล์ที่เป็นปัญหา (&A)", AutoSize = true, Checked = true };

        public string Description { get { return _what.Text.Trim(); } }
        public string Contact { get { return _contact.Text.Trim(); } }
        public bool AttachText { get { return _attach.Visible && _attach.Checked; } }
        public ReportChannel Channel { get; private set; }

        /// <param name="preview">Builds the report text for "ดูข้อมูลที่จะส่ง" (description, contact, attach) → body.</param>
        public ReportForm(string description, string contact, bool hasText, string to, Func<string, string, bool, string> preview)
        {
            Text = "แจ้งปัญหาการใช้งาน";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            t.Controls.Add(new Label { Text = "เกิดปัญหาอะไร บอกสั้นๆ ก็ได้ เช่น กำลังทำอะไร แล้วเห็นอะไร (&W)", AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
            _what.Text = description ?? "";
            _what.AccessibleName = "เกิดปัญหาอะไร";
            t.Controls.Add(_what);
            t.Controls.Add(new Label { Text = "ชื่อ อีเมล หรือเบอร์โทรสำหรับติดต่อกลับ (ไม่บังคับ) (&C)", AutoSize = true, Margin = new Padding(0, 8, 0, 2) });
            _contact.Text = contact ?? "";
            _contact.AccessibleName = "ชื่อ อีเมล หรือเบอร์โทรสำหรับติดต่อกลับ ไม่บังคับ";
            t.Controls.Add(_contact);
            _attach.Visible = hasText;
            t.Controls.Add(_attach);
            var info = new Label
            {
                AutoSize = true, MaximumSize = new Size(470, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 8, 0, 4),
                Text = "จะส่งถึง " + to + " พร้อมรุ่นโปรแกรม การตั้งค่า และข้อผิดพลาดล่าสุดให้อัตโนมัติ (ไม่ส่ง API key) " +
                       "โปรแกรมจะเปิดหน้าอีเมลที่กรอกไว้ให้แล้ว เหลือแค่กดส่ง",
            };
            t.Controls.Add(info);

            var send = new Button { Text = "ส่งทางอีเมล (&S)", AutoSize = true };
            var github = new Button { Text = "ส่งทาง GitHub (&G)", AutoSize = true };
            var view = new Button { Text = "ดูข้อมูลที่จะส่ง (&V)", AutoSize = true };
            var cancel = new Button { Text = "ยกเลิก", AutoSize = true, DialogResult = DialogResult.Cancel };
            send.Click += (o, e) => Done(ReportChannel.Email);
            github.Click += (o, e) => Done(ReportChannel.GitHub);
            view.Click += (o, e) =>
            {
                if (!Check()) return;
                try { ShowText(this, preview(Description, Contact, AttachText)); }
                catch (Exception ex) { MessageBox.Show(this, ex.GetBaseException().Message, Text); }
            };
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            bp.Controls.Add(send); bp.Controls.Add(github); bp.Controls.Add(view); bp.Controls.Add(cancel);
            t.Controls.Add(bp);
            Controls.Add(t);
            AcceptButton = null;          // Enter makes a new line in the description; Alt+S sends
            CancelButton = cancel;
            Shown += (o, e) => { _what.Focus(); _what.SelectionStart = _what.TextLength; };
        }

        private bool Check()
        {
            if (Description.Length > 0) return true;
            MessageBox.Show(this, "กรุณาพิมพ์ว่าเกิดปัญหาอะไร สั้นๆ ก็ได้", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _what.Focus();
            return false;
        }

        private void Done(ReportChannel c)
        {
            if (!Check()) return;
            Channel = c;
            DialogResult = DialogResult.OK;
        }

        /// <summary>A read-only window for the whole report (screen readers read it line by line).</summary>
        public static void ShowText(IWin32Window owner, string text)
        {
            using (var f = new Form { Text = "ข้อมูลที่จะส่ง", Width = 720, Height = 520, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Font = new Font("Tahoma", 10f) })
            {
                var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true, Dock = DockStyle.Fill, Text = (text ?? "").Replace("\n", "\r\n") };
                box.AccessibleName = "ข้อมูลที่จะส่ง";
                var close = new Button { Text = "ปิด", Dock = DockStyle.Bottom, DialogResult = DialogResult.Cancel };
                f.Controls.Add(box); f.Controls.Add(close);
                f.CancelButton = close;
                f.Shown += (o, e) => { box.Focus(); box.Select(0, 0); };
                f.ShowDialog(owner);
            }
        }
    }
}
