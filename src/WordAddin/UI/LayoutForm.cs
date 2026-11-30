using System;
using System.Drawing;
using System.Windows.Forms;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>F4 in the preview: correct the automatic layout of the paragraph at the caret (kept with the document).</summary>
    public sealed class LayoutForm : Form
    {
        public static readonly string[] Kinds = { "body", "block", "heading1", "heading2", "heading3", "list", "break", "join", "auto" };
        private static readonly string[] Names =
        {
            "ย่อหน้า (บรรทัดแรกเริ่มเซลล์ที่ 3)",
            "ไม่ใช่ย่อหน้า: ชิดซ้ายทุกบรรทัด",
            "หัวเรื่องระดับ 1 (กึ่งกลางบรรทัด)",
            "หัวเรื่องระดับ 2 (เริ่มเซลล์ที่ 5)",
            "หัวเรื่องระดับ 3 (เริ่มเซลล์ที่ 1)",
            "รายการข้อ (ข้อแรกเซลล์ที่ 1 บรรทัดต่อเซลล์ที่ 3)",
            "เริ่มย่อหน้าใหม่ที่บรรทัดนี้ของต้นฉบับ",
            "รวมบรรทัดนี้ของต้นฉบับเข้ากับย่อหน้าด้านบน",
            "ให้โปรแกรมจัดเอง (ลบการแก้ของย่อหน้านี้)",
        };
        private readonly ListBox _list = new ListBox { Width = 440, Height = 190, IntegralHeight = false };

        public string Kind { get { return _list.SelectedIndex >= 0 ? Kinds[_list.SelectedIndex] : null; } }

        public LayoutForm(string paragraph, string current)
        {
            Text = "รูปแบบย่อหน้านี้";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            t.Controls.Add(new Label { Text = "ย่อหน้า: " + paragraph, AutoSize = true, MaximumSize = new Size(450, 0) });
            t.Controls.Add(new Label { Text = "จัดเป็น (&L)", AutoSize = true, Margin = new Padding(0, 8, 0, 2) });
            _list.Items.AddRange(Names);
            _list.AccessibleName = "จัดย่อหน้านี้เป็น";
            int cur = Array.IndexOf(Kinds, current ?? "");
            _list.SelectedIndex = cur >= 0 ? cur : 0;
            t.Controls.Add(_list);
            t.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(450, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 6, 0, 0),
                Text = "การแก้นี้จำไว้กับเอกสาร ไม่ต้องแก้ต้นฉบับ แปลครั้งต่อไปจะจัดแบบนี้เสมอ",
            });
            var ok = new Button { Text = "ตกลง", AutoSize = true, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "ยกเลิก", AutoSize = true, DialogResult = DialogResult.Cancel };
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            bp.Controls.Add(cancel); bp.Controls.Add(ok);
            t.Controls.Add(bp);
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;
            _list.DoubleClick += (o, e) => { DialogResult = DialogResult.OK; };
            Shown += (o, e) => _list.Focus();
        }
    }
}
