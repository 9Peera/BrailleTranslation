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
    /// คำแก้ร่วมของทีม: corrections shared through a folder on the foundation's network.
    /// Everyone uses the approved list; members send their own corrections; the approver accepts or rejects them.
    /// </summary>
    public sealed class TeamForm : Form
    {
        private readonly BrailleHost _host;
        private readonly Label _state = new Label { AutoSize = true, MaximumSize = new Size(720, 0) };
        private readonly ListView _approved = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, Width = 720, Height = 170 };
        private readonly ListView _proposals = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, Width = 720, Height = 170, CheckBoxes = true };
        private readonly CheckBox _approver = new CheckBox { Text = "ฉันเป็นผู้อนุมัติคำแก้ของทีม (&P)", AutoSize = true };
        private readonly Panel _approverPanel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        private List<Dictionary<string, object>> _team = new List<Dictionary<string, object>>(), _props = new List<Dictionary<string, object>>();

        private string Folder { get { return _host.Settings.TeamFolder; } }

        public TeamForm(BrailleHost host)
        {
            _host = host;
            Text = "คำแก้ร่วมของทีม";
            Font = new Font("Tahoma", 10f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10); KeyPreview = true;

            foreach (var lv in new[] { _approved, _proposals })
            {
                if (lv == _proposals) lv.Columns.Add("ผู้เสนอ", 110);
                lv.Columns.Add("คำ", 160); lv.Columns.Add("อักษรเบรลล์ / คำที่ถูก", 200); lv.Columns.Add("จุด", 140);
                lv.Columns.Add(lv == _proposals ? "ของทีมตอนนี้" : "อนุมัติโดย", 110);
            }
            _approved.AccessibleName = "คำแก้ที่ทีมอนุมัติแล้ว";
            _proposals.AccessibleName = "คำแก้ที่รออนุมัติ (เลือกด้วย Space)";
            _approver.Checked = host.Settings.TeamApprover;

            var changeFolder = new Button { Text = "เปลี่ยนโฟลเดอร์ร่วม (&F)…", AutoSize = true };
            var send = new Button { Text = "ส่งคำแก้ของฉันให้ทีมพิจารณา (&S)", AutoSize = true };
            var export = new Button { Text = "ส่งออกคำแก้ของฉัน (&E)…", AutoSize = true };
            var import = new Button { Text = "นำเข้าคำแก้จากไฟล์ (&I)…", AutoSize = true };
            var remove = new Button { Text = "เอาคำที่เลือกออกจากทีม (&D)", AutoSize = true };
            var approve = new Button { Text = "อนุมัติที่เลือก (&A)", AutoSize = true };
            var reject = new Button { Text = "ไม่อนุมัติที่เลือก (&R)", AutoSize = true };
            var close = new Button { Text = "ปิด", AutoSize = true, DialogResult = DialogResult.Cancel };

            var row1 = new FlowLayoutPanel { AutoSize = true };
            row1.Controls.AddRange(new Control[] { changeFolder, send, export, import });
            var approvedLabel = new Label { Text = "คำแก้ที่ทีมอนุมัติแล้ว ทุกคนในทีมใช้ในการแปล (&T)", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            var propLabel = new Label { Text = "คำแก้ที่สมาชิกส่งมา รออนุมัติ — กด Space เลือก (&W)", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            var propButtons = new FlowLayoutPanel { AutoSize = true };
            propButtons.Controls.AddRange(new Control[] { approve, reject, remove });
            _approverPanel.Controls.AddRange(new Control[] { propLabel, _proposals, propButtons });
            var help = new Label
            {
                AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = SystemColors.GrayText,
                Text = "คำแก้ของทีมอยู่ในโฟลเดอร์ร่วม (team-rules.json) คำแก้ของคุณเองยังใช้ก่อนคำแก้ของทีมเสมอ " +
                       "เวลาแก้คำแล้วเลือก \"ทั้งองค์กร\" คำนั้นจะถูกส่งให้ทีมพิจารณาโดยอัตโนมัติ",
            };
            var all = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            all.Controls.AddRange(new Control[] { _state, row1, approvedLabel, _approved, _approver, _approverPanel, help, close });
            Controls.Add(all);
            CancelButton = close;

            changeFolder.Click += (o, e) => ChangeFolder();
            send.Click += (o, e) => Do(() =>
            {
                int n = _host.Service(c => c.TeamPropose(Folder, Environment.UserName));
                Say(n == 0 ? "ไม่มีคำแก้ใหม่ที่ต้องส่ง (ทีมมีครบแล้ว)" : string.Format("ส่งคำแก้ {0} คำให้ทีมพิจารณาแล้ว", n));
            });
            export.Click += (o, e) => Do(Export);
            import.Click += (o, e) => Do(Import);
            approve.Click += (o, e) => Do(() => Decide(true));
            reject.Click += (o, e) => Do(() => Decide(false));
            remove.Click += (o, e) => Do(RemoveFromTeam);
            _approver.CheckedChanged += (o, e) =>
            {
                _host.Settings.TeamApprover = _approver.Checked;
                _host.SaveSettingsNow();
                _approverPanel.Visible = _approver.Checked;
                if (_approver.Checked) Do(Reload);
            };
            KeyDown += (o, e) => { if (e.KeyCode == Keys.F5) { Do(Reload); e.Handled = true; } };
            _approverPanel.Visible = _approver.Checked;
            Shown += (o, e) => Do(Reload);
        }

        private void Do(Action a)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try { a(); }
            catch (Exception ex) { _host.ShowError(ex); }
            finally { Cursor.Current = old; }
        }

        private void Say(string text) { MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); Reload(); }

        private void Reload()
        {
            var st = _host.Service(c => c.TeamStatus(Folder));
            bool ok = st["reachable"] is bool && (bool)st["reachable"];
            _team = ok ? _host.Service(c => c.TeamList(Folder)) : new List<Dictionary<string, object>>();
            _props = ok && _approver.Checked ? _host.Service(c => c.TeamProposals(Folder)) : new List<Dictionary<string, object>>();
            _state.Text = ok
                ? string.Format("โฟลเดอร์ร่วม: {0}\nทีมอนุมัติแล้ว {1} คำ · รออนุมัติ {2} คำ", Folder, _team.Count, Convert.ToInt32(st["proposals"]))
                : "เข้าโฟลเดอร์ร่วมไม่ได้: " + Folder + "\n(ตรวจการเชื่อมต่อเครือข่าย หรือเปลี่ยนโฟลเดอร์) การแปลยังใช้คำแก้ของคุณเองได้ตามปกติ";
            Fill(_approved, _team, false);
            Fill(_proposals, _props, true);
        }

        private static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }

        private static void Fill(ListView lv, List<Dictionary<string, object>> rules, bool proposals)
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var r in rules)
            {
                bool braille = S(r, "Kind") != "Text";
                var cols = new List<string>();
                if (proposals) cols.Add(S(r, "who"));
                cols.Add(S(r, "Source"));
                cols.Add(S(r, "Result").Replace("|", " "));
                cols.Add(braille ? Dots(S(r, "Result")) : "(แก้คำ)");
                cols.Add(proposals ? (r.ContainsKey("teamResult") && r["teamResult"] != null ? S(r, "teamResult") : "คำใหม่") : S(r, "ApprovedBy"));
                lv.Items.Add(new ListViewItem(cols.ToArray()));
            }
            lv.EndUpdate();
        }

        /// <summary>⠛⠥ → "1245 136", so the dots can be read with a screen reader.</summary>
        public static string Dots(string cells)
        {
            var parts = new List<string>();
            foreach (var ch in cells ?? "")
            {
                if (ch < '⠀' || ch > '⣿') continue;
                int b = ch - 0x2800;
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) if ((b & (1 << i)) != 0) sb.Append((char)('1' + i));
                parts.Add(sb.Length == 0 ? "0" : sb.ToString());
            }
            return string.Join(" ", parts);
        }

        private void ChangeFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "เลือกโฟลเดอร์ร่วมของทีม (เช่น \\\\server\\braille\\คำแก้)", ShowNewFolderButton = true })
            {
                if (Directory.Exists(Folder)) d.SelectedPath = Folder;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _host.Settings.TeamFolder = d.SelectedPath;
                _host.SaveSettingsNow();
            }
            Reload();
        }

        private void Export()
        {
            using (var d = new SaveFileDialog { Filter = "คำแก้ (*.json)|*.json", FileName = "คำแก้-" + Environment.UserName + ".json", OverwritePrompt = true })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int n = _host.Service(c => c.ExportRules(d.FileName));
                Say(string.Format("ส่งออกคำแก้ {0} คำ ไปที่ {1}", n, d.FileName));
            }
        }

        private void Import()
        {
            using (var d = new OpenFileDialog { Filter = "คำแก้ (*.json)|*.json|ทุกไฟล์ (*.*)|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int n = _host.Service(c => c.ImportRules(d.FileName));
                Say(string.Format("เพิ่มคำแก้ {0} คำ เป็นคำแก้ของคุณ (คำที่มีอยู่แล้วไม่ซ้ำ)", n));
            }
        }

        private void Decide(bool approve)
        {
            var chosen = _proposals.CheckedIndices.Cast<int>().Concat(_proposals.SelectedIndices.Cast<int>()).Distinct()
                .Where(i => i < _props.Count).Select(i => _props[i]).ToList();
            if (_proposals.CheckedIndices.Count > 0) chosen = _proposals.CheckedIndices.Cast<int>().Where(i => i < _props.Count).Select(i => _props[i]).ToList();
            if (chosen.Count == 0) { MessageBox.Show(this, "เลือกคำในรายการรออนุมัติก่อน (Space)", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var q = string.Format("{0} {1} คำ?\n\n{2}", approve ? "อนุมัติให้ทุกคนในทีมใช้" : "ไม่อนุมัติ และเอาออกจากรายการรอ", chosen.Count,
                string.Join("\n", chosen.Take(10).Select(r => S(r, "Source") + " → " + S(r, "Result"))) + (chosen.Count > 10 ? "\n…" : ""));
            if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int n = _host.Service(c => c.TeamDecide(Folder, chosen, approve, Environment.UserName));
            Say(string.Format(approve ? "อนุมัติแล้ว {0} คำ" : "ไม่อนุมัติ {0} คำ", n));
        }

        private void RemoveFromTeam()
        {
            var chosen = _approved.SelectedIndices.Cast<int>().Where(i => i < _team.Count).Select(i => _team[i]).ToList();
            if (chosen.Count == 0) { MessageBox.Show(this, "เลือกคำในรายการที่ทีมอนุมัติแล้วก่อน", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (MessageBox.Show(this, string.Format("เอา {0} คำออกจากคำแก้ของทีม? ทุกคนจะไม่ใช้คำแก้นี้อีก", chosen.Count), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            int n = chosen.Count(r => _host.Service(c => c.TeamRemove(Folder, r)));
            Say(string.Format("เอาออกจากทีมแล้ว {0} คำ", n));
        }
    }
}
