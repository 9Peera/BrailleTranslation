using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// รูปภาพในเอกสาร: every picture of the Word document (inserted with Word, or there already), how each is
    /// translated (a tactile graphic, its description in words, or not at all), and the way to format each one.
    /// </summary>
    public sealed class PicturesForm : Form
    {
        private readonly ListBox _list = new ListBox { Width = 640, Height = 260, HorizontalScrollbar = true };
        private readonly Func<List<string>> _rows;

        public PicturesForm(BrailleHost host, Func<List<string>> rows, Action<int> format, Action<int> goTo, Action<int> applyToAll, string defaultNote)
        {
            _rows = rows;
            Text = "รูปภาพในเอกสาร — ภาพนูน";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            _list.AccessibleName = "รูปภาพในเอกสาร";

            var label = new Label { Text = "รูปภาพในเอกสาร ตามลำดับ (&L)", AutoSize = true };
            var formatBtn = new Button { Text = "จัดรูปแบบภาพนูน... (&F)", AutoSize = true };
            var goBtn = new Button { Text = "ไปที่ภาพในเอกสาร (&G)", AutoSize = true };
            var allBtn = new Button { Text = "ใช้การจัดรูปแบบนี้กับทุกภาพ (&A)", AutoSize = true };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = SystemColors.GrayText,
                Text = "รูปภาพแปลตรงตำแหน่งในเอกสาร คำอธิบายภาพ (Alt Text) แสดงเป็นอักษรเบรลล์ด้านบนภาพ " + defaultNote,
            };
            Action<Action<int>> withSelected = a =>
            {
                int i = _list.SelectedIndex;
                if (i < 0) return;
                try { a(i); } catch (Exception ex) { host.ShowError(ex); }
                Reload(i);
            };
            formatBtn.Click += (o, e) => withSelected(format);
            goBtn.Click += (o, e) => withSelected(i => { goTo(i); Close(); });
            allBtn.Click += (o, e) => withSelected(applyToAll);
            _list.DoubleClick += (o, e) => withSelected(format);
            _list.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { withSelected(format); e.Handled = e.SuppressKeyPress = true; } };

            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.AddRange(new Control[] { formatBtn, goBtn, allBtn, close });
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.AddRange(new Control[] { label, _list, buttons, help });
            Controls.Add(all);
            CancelButton = close;
            Reload(0);
        }

        private void Reload(int keep)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var r in _rows()) _list.Items.Add(r);
            _list.EndUpdate();
            if (_list.Items.Count > 0) _list.SelectedIndex = Math.Max(0, Math.Min(keep, _list.Items.Count - 1));
        }
    }
}
