using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin.UI
{
    /// <summary>
    /// แปลและพิมพ์ทั้งโฟลเดอร์: many files translated into one output folder (a BRF each), then embossed as a queue.
    /// The list (batch.tsv in the output folder) remembers what was printed, so the work can go on later —
    /// from the page where the paper jammed, or only the damaged pages.
    /// </summary>
    public sealed class BatchForm : Form
    {
        private readonly BrailleHost _host;
        private readonly List<BatchItem> _items = new List<BatchItem>();
        private readonly ListView _list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, Width = 760, Height = 300, MultiSelect = true };
        private readonly TextBox _out = new TextBox { Width = 520 };
        private readonly CheckBox _sub = new CheckBox { Text = "รวมโฟลเดอร์ย่อย (&S)", AutoSize = true };
        private readonly CheckBox _margins = new CheckBox { Text = "เติมขอบตามการตั้งค่าหน้ากระดาษตอนพิมพ์ (&M)", AutoSize = true };
        private readonly TextBox _range = new TextBox { Width = 200, Text = "ทั้งหมด" };
        private readonly Label _status = new Label { AutoSize = true, MaximumSize = new Size(760, 0) };
        private readonly Button _translate = new Button { Text = "แปลทั้งหมด (&T)", AutoSize = true };
        private readonly Button _print = new Button { Text = "พิมพ์ที่เลือก (&P)", AutoSize = true };
        private readonly Button _stop = new Button { Text = "หยุด (&X)", AutoSize = true, Enabled = false };
        private bool _busy, _stopAsked;

        public BatchForm(BrailleHost host, IEnumerable<string> files)
        {
            _host = host;
            Text = "แปลและพิมพ์ทั้งโฟลเดอร์";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.Sizable; MinimizeBox = true;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowOnly;
            Padding = new Padding(10); KeyPreview = true;

            _list.Columns.Add("ไฟล์", 260); _list.Columns.Add("หน้า", 60); _list.Columns.Add("สถานะ", 220); _list.Columns.Add("พิมพ์แล้ว", 200);
            _list.AccessibleName = "รายการไฟล์";
            _out.AccessibleName = "โฟลเดอร์ผลลัพธ์"; _range.AccessibleName = "หน้าที่จะพิมพ์";

            var addFiles = new Button { Text = "เพิ่มไฟล์ (&A)…", AutoSize = true };
            var addFolder = new Button { Text = "เพิ่มโฟลเดอร์ (&F)…", AutoSize = true };
            var remove = new Button { Text = "เอาออกจากรายการ (&D)", AutoSize = true };
            var chooseOut = new Button { Text = "เลือก (&O)…", AutoSize = true };
            var openList = new Button { Text = "เปิดรายการเดิม (&L)…", AutoSize = true };
            var openFolder = new Button { Text = "เปิดโฟลเดอร์ผลลัพธ์ (&E)", AutoSize = true };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };

            var top = new FlowLayoutPanel { AutoSize = true };
            top.Controls.AddRange(new Control[] { addFiles, addFolder, _sub, remove });
            var outRow = new FlowLayoutPanel { AutoSize = true };
            outRow.Controls.AddRange(new Control[] { new Label { Text = "เก็บไฟล์อักษรเบรลล์ที่ (&U)", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, _out, chooseOut, openList });
            var printRow = new FlowLayoutPanel { AutoSize = true };
            _margins.Checked = host.Settings.MarginsAtPrint;
            printRow.Controls.AddRange(new Control[] { _translate, _stop, _margins, new Label { Text = "หน้าที่จะพิมพ์ (&R)", AutoSize = true, Margin = new Padding(12, 6, 4, 0) }, _range, _print, openFolder, close });
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(760, 0), ForeColor = SystemColors.GrayText,
                Text = "แปลทุกไฟล์ด้วยการตั้งค่าปัจจุบัน (ตาราง หน้ากระดาษ คำแก้ของคุณและของทีม) แล้วเลือกไฟล์ที่จะพิมพ์ " +
                       "หน้าที่จะพิมพ์: ทั้งหมด, 12- (ต่อจากหน้า 12 หลังกระดาษติด), 3, 7 (พิมพ์ซ้ำเฉพาะหน้าที่เสีย) " +
                       "รายการนี้บันทึกไว้ในโฟลเดอร์ผลลัพธ์ (batch.tsv) เปิดทำต่อวันหลังได้",
            };
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.AddRange(new Control[] { top, _list, outRow, printRow, _status, help });
            Controls.Add(all);
            CancelButton = close;

            addFiles.Click += (o, e) => AddFiles();
            addFolder.Click += (o, e) => AddFolder();
            remove.Click += (o, e) => RemoveSelected();
            chooseOut.Click += (o, e) => ChooseOut();
            openList.Click += (o, e) => OpenList();
            openFolder.Click += (o, e) => { if (Directory.Exists(_out.Text)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_out.Text) { UseShellExecute = true }); };
            _translate.Click += (o, e) => Run(TranslateAll);
            _print.Click += (o, e) => Run(PrintSelected);
            _stop.Click += (o, e) => { _stopAsked = true; _status.Text = "จะหยุดหลังไฟล์นี้"; };
            _list.KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; }
                else if (e.KeyCode == Keys.A && e.Control) { foreach (ListViewItem i in _list.Items) i.Selected = true; e.Handled = true; }
            };
            FormClosing += (o, e) => { if (_busy) { _stopAsked = true; e.Cancel = true; } };

            if (files != null) foreach (var f in files) Add(f);
            if (_items.Count > 0) _out.Text = Path.Combine(Path.GetDirectoryName(_items[0].Source) ?? "", "อักษรเบรลล์");
            Refill();
        }

        private void Add(string path)
        {
            if (Directory.Exists(path)) { foreach (var f in BatchList.FilesIn(path, _sub.Checked)) Add(f); return; }
            if (!File.Exists(path) || _items.Any(i => string.Equals(i.Source, path, StringComparison.OrdinalIgnoreCase))) return;
            _items.Add(new BatchItem { Source = Path.GetFullPath(path) });
        }

        private void AddFiles()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "เลือกไฟล์ที่จะแปล",
                Filter = "เอกสาร|*.docx;*.txt;*.md;*.html;*.htm;*.epub;*.pdf;*.xml;*.jpg;*.jpeg;*.png;*.tif;*.tiff|ทุกไฟล์ (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                foreach (var f in d.FileNames) Add(f);
                if (_out.Text.Length == 0) _out.Text = Path.Combine(Path.GetDirectoryName(d.FileNames[0]) ?? "", "อักษรเบรลล์");
            }
            Refill();
        }

        private void AddFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "เลือกโฟลเดอร์ที่มีเอกสารที่จะแปล" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int before = _items.Count;
                Add(d.SelectedPath);
                if (_out.Text.Length == 0) _out.Text = Path.Combine(d.SelectedPath, "อักษรเบรลล์");
                _status.Text = string.Format("เพิ่ม {0} ไฟล์", _items.Count - before);
            }
            Refill();
        }

        private void RemoveSelected()
        {
            foreach (var i in Selected().ToList()) _items.Remove(i);
            Refill();
        }

        private void ChooseOut()
        {
            using (var d = new FolderBrowserDialog { Description = "เลือกโฟลเดอร์ที่จะเก็บไฟล์อักษรเบรลล์ (.brf)", ShowNewFolderButton = true })
            {
                if (Directory.Exists(_out.Text)) d.SelectedPath = _out.Text;
                if (d.ShowDialog(this) == DialogResult.OK) _out.Text = d.SelectedPath;
            }
        }

        /// <summary>A batch of another day: its list from batch.tsv (in the output folder).</summary>
        private void OpenList()
        {
            using (var d = new OpenFileDialog { Title = "เปิดรายการเดิม (batch.tsv ในโฟลเดอร์ผลลัพธ์)", Filter = "รายการ (batch.tsv)|batch.tsv|ทุกไฟล์ (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var folder = Path.GetDirectoryName(d.FileName) ?? "";
                _items.Clear();
                _items.AddRange(BatchList.Load(folder));
                _out.Text = folder;
                _status.Text = string.Format("เปิดรายการเดิม {0} ไฟล์ — พิมพ์แล้ว {1} ไฟล์", _items.Count, _items.Count(i => i.Printed.Length > 0));
            }
            Refill();
        }

        private IEnumerable<BatchItem> Selected()
        {
            return _list.SelectedIndices.Cast<int>().Where(i => i < _items.Count).Select(i => _items[i]);
        }

        private void Refill()
        {
            var sel = new HashSet<int>(_list.SelectedIndices.Cast<int>());
            _list.BeginUpdate();
            _list.Items.Clear();
            for (int n = 0; n < _items.Count; n++)
            {
                var i = _items[n];
                var row = new ListViewItem(new[] { i.Name, i.Pages > 0 ? i.Pages.ToString() : "", i.Status + (i.Error.Length > 0 ? ": " + i.Error : ""),
                    i.Printed.Length > 0 ? i.Printed + " (" + i.PrintedAt + ")" : "" });
                row.Selected = sel.Contains(n);
                _list.Items.Add(row);
            }
            _list.EndUpdate();
            _print.Enabled = !_busy && _items.Any(i => File.Exists(i.Brf));
            _translate.Enabled = !_busy && _items.Count > 0;
        }

        private void ShowItem(BatchItem item)
        {
            int n = _items.IndexOf(item);
            if (n < 0 || n >= _list.Items.Count) return;
            var row = _list.Items[n];
            row.SubItems[1].Text = item.Pages > 0 ? item.Pages.ToString() : "";
            row.SubItems[2].Text = item.Status + (item.Error.Length > 0 ? ": " + item.Error : "");
            row.SubItems[3].Text = item.Printed.Length > 0 ? item.Printed + " (" + item.PrintedAt + ")" : "";
        }

        private void Run(Action work)
        {
            _busy = true; _stopAsked = false;
            _translate.Enabled = _print.Enabled = false; _stop.Enabled = true;
            try { work(); }
            catch (Exception ex) { _host.ShowError(ex); }
            finally
            {
                _busy = false; _stop.Enabled = false;
                if (Directory.Exists(_out.Text)) try { BatchList.Save(_out.Text, _items); } catch { }
                Refill();
            }
        }

        private void TranslateAll()
        {
            if (_out.Text.Trim().Length == 0) { ChooseOut(); if (_out.Text.Trim().Length == 0) return; }
            Directory.CreateDirectory(_out.Text);
            // files already translated keep their BRF; the rest get a name of their own
            var taken = _items.Where(i => i.Brf.Length > 0).Select(i => i.Brf).ToList();
            var todo = _items.Where(i => !File.Exists(i.Brf) || i.Status.StartsWith("แปลไม่ได้") || i.Status == "รอแปล").ToList();
            if (todo.Count == 0)
            {
                if (MessageBox.Show(this, "ทุกไฟล์แปลแล้ว แปลใหม่ทั้งหมดไหม? (เช่น หลังแก้คำหรือเปลี่ยนการตั้งค่า)", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                todo = _items.ToList();
            }
            int done = 0, failed = 0, pages = 0;
            foreach (var item in todo)
            {
                if (_stopAsked) break;
                if (item.Brf.Length == 0 || !string.Equals(Path.GetDirectoryName(item.Brf), Path.GetFullPath(_out.Text).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    item.Brf = BatchList.OutputFor(item.Source, _out.Text, taken);
                item.Status = "กำลังแปล…"; item.Error = "";
                ShowItem(item);
                _status.Text = string.Format("กำลังแปล {0}/{1}: {2}", done + failed + 1, todo.Count, item.Name);
                Application.DoEvents();
                try
                {
                    var res = _host.TranslateFile(item.Source, item.Brf);
                    item.Pages = res.PageCount; pages += res.PageCount;
                    int checks = res.Checks.Count;
                    item.Status = checks > 0 ? string.Format("แปลแล้ว (ตรวจ {0} เรื่อง)", checks) : "แปลแล้ว";
                    item.Printed = ""; item.PrintedAt = "";
                    done++;
                }
                catch (Exception ex)
                {
                    item.Status = "แปลไม่ได้"; item.Error = ex.GetBaseException().Message; failed++;
                }
                ShowItem(item);
                Application.DoEvents();
            }
            _status.Text = string.Format("แปลเสร็จ {0} ไฟล์ รวม {1} หน้า{2}{3}", done, pages, failed > 0 ? string.Format(", แปลไม่ได้ {0} ไฟล์", failed) : "",
                _stopAsked ? " (หยุดก่อนครบ)" : "");
            System.Media.SystemSounds.Asterisk.Play();
        }

        private void PrintSelected()
        {
            var chosen = Selected().Where(i => File.Exists(i.Brf)).ToList();
            if (chosen.Count == 0) chosen = _items.Where(i => File.Exists(i.Brf) && i.Printed.Length == 0).ToList();
            if (chosen.Count == 0) { MessageBox.Show(this, "เลือกไฟล์ที่แปลแล้วในรายการก่อน", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!_host.EnsureEmbosser(this)) return;
            // pages of each file, from the range typed
            var jobs = new List<Tuple<BatchItem, string, List<int>, int>>();
            foreach (var item in chosen)
            {
                var brf = File.ReadAllText(item.Brf, Encoding.ASCII);
                int count = BrfPages.Split(brf).Count;
                List<int> pages;
                try { pages = PageRange.Parse(_range.Text, count); }
                catch (FormatException ex) { MessageBox.Show(this, item.Name + ": " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); _range.Focus(); return; }
                jobs.Add(Tuple.Create(item, brf, pages, count));
            }
            var s = _host.Settings;
            var msg = string.Format("ส่ง {0} ไฟล์ รวม {1} หน้า ไปยัง \"{2}\" ({3}) จำนวน {4} ชุด?\n\n{5}\n\n{6}", jobs.Count, jobs.Sum(j => j.Item3.Count), s.Embosser, s.Model.Name, s.Copies,
                string.Join("\n", jobs.Take(15).Select(j => j.Item1.Name + ": " + PageRange.Describe(j.Item3, j.Item4))) + (jobs.Count > 15 ? "\n…" : ""),
                _margins.Checked ? s.DescribeLayout() : s.DescribeLayout() + " — ไม่เติมขอบ (ไฟล์มีขอบอยู่แล้ว)");
            if (MessageBox.Show(this, msg, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int sent = 0;
            foreach (var j in jobs)
            {
                if (_stopAsked) break;
                var item = j.Item1;
                _status.Text = string.Format("กำลังส่ง {0}/{1}: {2}", sent + 1, jobs.Count, item.Name);
                Application.DoEvents();
                var brf = j.Item3.Count == j.Item4 ? j.Item2 : BrfPages.Select(j.Item2, j.Item3);
                _host.SendBrf(brf, Path.GetFileNameWithoutExtension(item.Brf) + " (อักษรเบรลล์)", s.Copies, _margins.Checked);
                item.Printed = j.Item3.Count == j.Item4 ? "ทั้งหมด" : _range.Text.Trim();
                item.PrintedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                item.Status = "ส่งพิมพ์แล้ว";
                ShowItem(item);
                try { BatchList.Save(_out.Text, _items); } catch { }
                sent++;
            }
            _status.Text = string.Format("ส่งพิมพ์แล้ว {0} ไฟล์ — ถ้ากระดาษติดหรือหน้าเสีย เลือกไฟล์นั้น ใส่หน้าที่จะพิมพ์ แล้วกดพิมพ์อีกครั้ง", sent);
        }
    }
}
