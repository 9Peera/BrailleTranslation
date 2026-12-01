using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// Before embossing: what will be sent, and which pages — all, from a page on (after a paper jam),
    /// or only some (to reprint damaged pages).
    /// </summary>
    public sealed class EmbossForm : Form
    {
        private readonly TextBox _info = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 560, Height = 190, TabStop = true };
        private readonly TextBox _range = new TextBox { Width = 260, Text = "ทั้งหมด" };
        private readonly Label _chosen = new Label { AutoSize = true, MaximumSize = new Size(560, 0) };
        private readonly CheckBox _margins = new CheckBox { Text = "เติมขอบตามการตั้งค่าหน้ากระดาษ (&M)", AutoSize = true, Visible = false };
        private readonly int _count;
        private readonly IList<string> _labels;

        public List<int> Pages { get; private set; }
        public string RangeText { get { return _range.Text.Trim(); } }
        public bool AddMargins { get { return _margins.Visible && _margins.Checked; } }

        public EmbossForm(string message, int pageCount, IList<string> labels, string range = null, bool? margins = null)
        {
            // a file opened here may have its margins already (from another program): the person decides
            if (margins.HasValue) { _margins.Visible = true; _margins.Checked = margins.Value; }
            _count = pageCount; _labels = labels;
            Text = "ส่งพิมพ์อักษรเบรลล์";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10); KeyPreview = true;
            _info.Text = (message ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            _info.AccessibleName = "รายละเอียดงานพิมพ์";
            if (!string.IsNullOrWhiteSpace(range)) _range.Text = range;
            _range.AccessibleName = "หน้าที่จะพิมพ์";

            var rangeLabel = new Label { Text = "หน้าที่จะพิมพ์ (&R)", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText,
                Text = "ทั้งหมด = ทุกหน้า · 12- = ตั้งแต่หน้า 12 ถึงหน้าสุดท้าย (พิมพ์ต่อหลังกระดาษติด) · 3, 7, 15-16 = เฉพาะหน้าที่เสีย · " +
                       "ก2 = หน้าปก/สารบัญ ใช้เลขหน้าตามที่พิมพ์บนหน้าอักษรเบรลล์",
            };
            var ok = new Button { Text = "พิมพ์", AutoSize = true };
            var cancel = new Button { Text = "ยกเลิก", AutoSize = true, DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) =>
            {
                try { Pages = PageRange.Parse(_range.Text, _count, _labels); DialogResult = DialogResult.OK; }
                catch (FormatException ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); _range.Focus(); _range.SelectAll(); }
            };
            _range.TextChanged += (o, e) => Describe();
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.Add(_info); all.Controls.Add(rangeLabel); all.Controls.Add(_range); all.Controls.Add(_chosen); all.Controls.Add(_margins); all.Controls.Add(help); all.Controls.Add(buttons);
            Controls.Add(all);
            AcceptButton = ok; CancelButton = cancel;
            Describe();
            Shown += (o, e) => _info.Focus();
        }

        private void Describe()
        {
            try { _chosen.Text = "จะพิมพ์: " + PageRange.Describe(PageRange.Parse(_range.Text, _count, _labels), _count, _labels); }
            catch (FormatException ex) { _chosen.Text = ex.Message; }
        }

        /// <summary>Asks; null when cancelled. <paramref name="range"/> comes back as typed (for the batch list).</summary>
        public static List<int> Ask(IWin32Window owner, string message, int pageCount, IList<string> labels, ref string range)
        {
            bool m = false;
            return Ask(owner, message, pageCount, labels, ref range, null, out m);
        }

        /// <summary>With <paramref name="margins"/> set: also asks whether to add the page margins (<paramref name="addMargins"/>).</summary>
        public static List<int> Ask(IWin32Window owner, string message, int pageCount, IList<string> labels, ref string range, bool? margins, out bool addMargins)
        {
            addMargins = false;
            using (var f = new EmbossForm(message, pageCount, labels, range, margins))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                range = PageRange.IsAll(f.RangeText) ? "ทั้งหมด" : f.RangeText;
                addMargins = f.AddMargins;
                return f.Pages;
            }
        }
    }
}
