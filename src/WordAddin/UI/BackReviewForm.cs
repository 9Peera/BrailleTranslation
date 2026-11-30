using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.Client;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// Reading a braille file back: words that read both as Thai and as English (⠛⠙ = "กด" or "good"). Each line
    /// says the reading chosen and the other one; checking a line takes the other reading. The choices can be
    /// remembered for the next file.
    /// </summary>
    public sealed class BackReviewForm : Form
    {
        private readonly CheckedListBox _list = new CheckedListBox { Width = 560, Height = 280, CheckOnClick = true };
        private readonly CheckBox _remember = new CheckBox { Text = "จำการอ่านที่เลือกไว้ใช้กับไฟล์ต่อไป (&R)", AutoSize = true, Checked = true };
        private readonly BackResult _res;

        public BackReviewForm(BackResult res)
        {
            _res = res;
            Text = "ตรวจคำที่อ่านได้ทั้งไทยและอังกฤษ";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            foreach (var r in res.Reviews)
                _list.Items.Add(string.Format("{0}  →  เปลี่ยนเป็น {1}  ({2})", r.Text, r.Alternative, r.English ? "อ่านเป็นอังกฤษ" : "อ่านเป็นไทย"));
            _list.AccessibleName = "คำที่อ่านได้สองแบบ: เลือก (Space) เพื่อเปลี่ยนเป็นอีกแบบ";
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            var intro = new Label
            {
                AutoSize = true, MaximumSize = new Size(560, 0),
                Text = string.Format("อักษรเบรลล์ไทยไม่มีเครื่องหมายบอกว่าคำใดเป็นภาษาอังกฤษ มี {0} คำที่อ่านได้ทั้งสองแบบ " +
                    "โปรแกรมเลือกให้จากคำรอบข้างแล้ว คำที่อ่านผิด ให้เลือก (Space) เพื่อเปลี่ยนเป็นอีกแบบ", res.Reviews.Count),
            };
            var ok = new Button { Text = "ตกลง", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "ใช้ตามที่โปรแกรมเลือก", AutoSize = true, DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.Add(intro); all.Controls.Add(_list); all.Controls.Add(_remember); all.Controls.Add(buttons);
            Controls.Add(all);
            AcceptButton = ok; CancelButton = cancel;
        }

        public bool Remember => _remember.Checked;

        public List<BackReview> Flipped => _list.CheckedIndices.Cast<int>().Select(i => _res.Reviews[i]).ToList();

        /// <summary>The text with the checked words changed to their other reading (in order of appearance).</summary>
        public static string Apply(BackResult res, ICollection<BackReview> flipped)
        {
            var sb = new StringBuilder();
            string text = res.Text;
            int at = 0;
            foreach (var r in res.Reviews)
            {
                int i = text.IndexOf(r.Text, at, StringComparison.Ordinal);
                if (i < 0) continue;
                sb.Append(text, at, i - at);
                sb.Append(flipped.Contains(r) ? r.Alternative : r.Text);
                at = i + r.Text.Length;
            }
            sb.Append(text, at, text.Length - at);
            return sb.ToString();
        }
    }
}
