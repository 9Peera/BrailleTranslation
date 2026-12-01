using System;
using System.Drawing;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>A newer Thai Braille Studio: what it is, and one button that downloads, checks and installs it.</summary>
    public sealed class UpdateForm : Form
    {
        private readonly TextBox _info = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 540, Height = 200 };
        private readonly ProgressBar _bar = new ProgressBar { Width = 540, Visible = false };
        private readonly Label _status = new Label { AutoSize = true, MaximumSize = new Size(540, 0) };
        private readonly Button _install = new Button { Text = "ติดตั้งรุ่นใหม่ (&I)", AutoSize = true };
        private readonly Button _page = new Button { Text = "ดูหน้าดาวน์โหลด (&W)", AutoSize = true };
        private readonly Button _close = new Button { Text = "ไว้ทีหลัง", AutoSize = true, DialogResult = DialogResult.Cancel };

        public UpdateForm(BrailleHost host, BrailleHost.UpdateCheck u)
        {
            Text = "Thai Braille Studio รุ่นใหม่";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            _info.AccessibleName = "รายละเอียดรุ่นใหม่";
            _info.Text = ("รุ่นใหม่: " + u.Latest.Describe() + "\r\nที่ติดตั้งอยู่: " + (u.Installed?.Describe() ?? "ไม่ทราบรุ่น") +
                          (u.Latest.Notes.Length > 0 ? "\r\n\r\n" + u.Latest.Notes : "") +
                          "\r\n\r\nกด \"ติดตั้งรุ่นใหม่\" โปรแกรมจะดาวน์โหลด ตรวจว่าไฟล์ถูกต้อง (SHA-256) แล้วเริ่มติดตั้ง " +
                          "ตัวติดตั้งจะรอให้ปิด Word, Notepad++ และ Thai Braille Studio ก่อน แล้วติดตั้งต่อเอง " +
                          "การตั้งค่าและคำแก้ของคุณยังอยู่ครบ").Replace("\r\n", "\n").Replace("\n", "\r\n");
            _install.Click += async (o, e) =>
            {
                _install.Enabled = false; _bar.Visible = true; _status.Text = "กำลังดาวน์โหลด…";
                try
                {
                    var pkg = await BrailleHost.DownloadUpdate(u, new Progress<int>(p => { _bar.Value = Math.Max(0, Math.Min(100, p)); }));
                    _status.Text = "ไฟล์ถูกต้อง กำลังเริ่มตัวติดตั้ง…";
                    BrailleHost.StartInstaller(pkg);
                    host.ShutdownService();
                    MessageBox.Show(this, "เริ่มติดตั้งแล้ว\n\nปิด Word, Notepad++ และ Thai Braille Studio ทุกหน้าต่าง ตัวติดตั้งจะทำต่อเองแล้วแจ้งเมื่อเสร็จ",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex)
                {
                    _status.Text = "ติดตั้งไม่ได้: " + ex.GetBaseException().Message;
                    _install.Enabled = true; _bar.Visible = false;
                    MessageBox.Show(this, _status.Text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            _page.Click += (o, e) => ReportSender.Open(string.IsNullOrEmpty(u.Release.Page) ? Updates.ReleasesPage : u.Release.Page);
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.AddRange(new Control[] { _install, _page, _close });
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.AddRange(new Control[] { _info, _bar, _status, buttons });
            Controls.Add(all);
            AcceptButton = _install; CancelButton = _close;
        }
    }
}
