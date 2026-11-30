using System;
using System.Drawing;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>สำรองและนำกลับ: the settings and one's own corrections in one file, for a new computer or for safe keeping.</summary>
    public sealed class BackupForm : Form
    {
        public BackupForm(BrailleHost host)
        {
            Text = "สำรองและนำกลับการตั้งค่าและคำแก้";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            var info = new Label
            {
                AutoSize = true, MaximumSize = new Size(520, 0),
                Text = "ข้อมูลสำรองเก็บการตั้งค่าทั้งหมด (ตาราง กระดาษ เครื่องพิมพ์ หัวกระดาษ หนังสือ โฟลเดอร์ร่วมของทีม) " +
                       "และคำแก้ของคุณไว้ในไฟล์เดียว (.tbsbackup) ใช้ย้ายไปเครื่องใหม่ หรือตั้งค่าเครื่องในห้องเรียนให้เหมือนกัน\n\n" +
                       "API key ของ Typhoon OCR ไม่ถูกเก็บในไฟล์นี้ ส่วนชื่อเครื่องพิมพ์และตำแหน่งโปรแกรมของเครื่องนี้จะไม่ถูกเปลี่ยนตอนนำกลับ",
            };
            var backup = new Button { Text = "สำรองข้อมูล (&B)…", AutoSize = true };
            var restore = new Button { Text = "นำข้อมูลกลับ (&R)…", AutoSize = true };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };
            backup.Click += (o, e) =>
            {
                using (var d = new SaveFileDialog { Filter = Backup.Filter, FileName = Backup.DefaultName(DateTime.Now), OverwritePrompt = true })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    try { MessageBox.Show(this, host.BackupTo(d.FileName), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
                    catch (Exception ex) { host.ShowError(ex); }
                }
            };
            restore.Click += (o, e) =>
            {
                using (var d = new OpenFileDialog { Filter = Backup.Filter })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    if (MessageBox.Show(this, "แทนการตั้งค่าปัจจุบันด้วยค่าในข้อมูลสำรอง และเพิ่มคำแก้ที่ยังไม่มี?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try { MessageBox.Show(this, host.RestoreFrom(d.FileName), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }
                    catch (Exception ex) { host.ShowError(ex); }
                }
            };
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.AddRange(new Control[] { backup, restore, close });
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.AddRange(new Control[] { info, buttons });
            Controls.Add(all);
            CancelButton = close;
        }
    }
}
