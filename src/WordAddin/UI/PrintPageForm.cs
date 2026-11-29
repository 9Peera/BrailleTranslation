using System;
using System.Drawing;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>Asks for the print page that starts at the cursor (หน้าอ้างอิงตาดี). Returns the marker text, or null.</summary>
    public sealed class PrintPageForm : Form
    {
        private readonly TextBox _page = new TextBox { Width = 120 };

        private PrintPageForm(string suggested)
        {
            Text = "แทรกหน้าอ้างอิงตาดี";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            var label = new Label { Text = "เลขหน้าตาดีที่เริ่มตรงนี้ (&N)", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) };
            _page.Text = suggested ?? "1";
            _page.AccessibleName = "เลขหน้าตาดีที่เริ่มตรงนี้";
            t.Controls.Add(label, 0, 0); t.Controls.Add(_page, 1, 0);
            var hint = new Label
            {
                AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText,
                Text = "จะแทรก [[หน้า n]] ที่ตำแหน่งเคอร์เซอร์ ตอนแปลจะกลายเป็นหน้าอ้างอิงตาดี (บรรทัดเส้นจุด 3-6 และเลขหน้า หรือที่มุมบน ตามการตั้งค่า) และไม่พิมพ์เป็นข้อความ",
            };
            t.Controls.Add(hint, 0, 1); t.SetColumnSpan(hint, 2);
            var ok = new Button { Text = "แทรก", AutoSize = true };
            var cancel = new Button { Text = "ยกเลิก", AutoSize = true, DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) =>
            {
                var v = _page.Text.Trim().Replace(" ", "");
                if (v.Length == 0 || v.Length > 12) { MessageBox.Show(this, "ใส่เลขหน้า 1–12 ตัวอักษร เช่น 12, 12ก, xii", Text); return; }
                DialogResult = DialogResult.OK;
            };
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            bp.Controls.Add(cancel); bp.Controls.Add(ok);
            t.Controls.Add(bp, 0, 2); t.SetColumnSpan(bp, 2);
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;
            Shown += (o, e) => { _page.Focus(); _page.SelectAll(); };
        }

        public static string Ask(IWin32Window owner, string suggested)
        {
            using (var f = new PrintPageForm(suggested))
                return f.ShowDialog(owner) == DialogResult.OK ? KeyShortcut.PrintPageMarker(f._page.Text.Trim().Replace(" ", "")) : null;
        }
    }
}
