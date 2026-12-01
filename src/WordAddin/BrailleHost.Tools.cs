using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin.Logic;
using ThaiBraille.WordAddin.UI;

namespace ThaiBraille.WordAddin
{
    /// <summary>Work on many files (batch), the team's corrections, backups, updates and the manual.</summary>
    public abstract partial class BrailleHost
    {
        /// <summary>The service, for the dialogs of this part (batch, team).</summary>
        public T Service<T>(Func<BrailleCoreClient, T> f) { return WithService(f); }

        /// <summary>The install folder: the parent of word\ and studio\.</summary>
        public static string InstallFolder
        {
            get
            {
                var dir = Path.GetDirectoryName(typeof(BrailleHost).Assembly.Location) ?? "";
                return Path.GetFullPath(Path.Combine(dir, ".."));
            }
        }

        public static BuildStamp InstalledStamp()
        {
            var dir = Path.GetDirectoryName(typeof(BrailleHost).Assembly.Location) ?? "";
            return BuildStamp.Load(Path.Combine(InstallFolder, "version.json")) ?? BuildStamp.Load(Path.Combine(dir, "version.json"));
        }

        // ---------------------------------------------------------------- manual (F1)

        public const string ManualOnline = "https://github.com/9Peera/BrailleTranslation/blob/main/docs/manual.md";

        public static string ManualPath(string ext = ".html")
        {
            var dir = Path.GetDirectoryName(typeof(BrailleHost).Assembly.Location) ?? "";
            foreach (var c in new[] { Path.Combine(InstallFolder, "docs", "manual" + ext), Path.Combine(dir, "docs", "manual" + ext) })
                if (File.Exists(c)) return c;
            return null;
        }

        /// <summary>F1 / "วิธีใช้": the Thai manual in the web browser (the copy installed with the program, or online).</summary>
        public void ShowHelp(IWin32Window owner)
        {
            var path = ManualPath();
            try
            {
                if (path != null) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                else ReportSender.Open(ManualOnline);
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "เปิดคู่มือไม่ได้: " + ex.Message + "\n\nอ่านคู่มือได้ที่ " + ManualOnline, Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>F1 in any window of this program opens the manual (not in Word's own window: Word keeps its help).</summary>
        private sealed class HelpKeyFilter : IMessageFilter
        {
            public BrailleHost Host;
            public bool PreFilterMessage(ref Message m)
            {
                const int WM_KEYDOWN = 0x100, VK_F1 = 0x70;
                if (m.Msg != WM_KEYDOWN || (int)(long)m.WParam != VK_F1 || Control.ModifierKeys != Keys.None) return false;
                var f = Form.ActiveForm;
                if (f == null) return false;
                Host.ShowHelp(f);
                return true;
            }
        }

        private HelpKeyFilter _helpKey;

        protected void InstallHelpKey()
        {
            if (_helpKey != null) return;
            try { _helpKey = new HelpKeyFilter { Host = this }; Application.AddMessageFilter(_helpKey); } catch { _helpKey = null; }
        }

        protected void RemoveHelpKey()
        {
            if (_helpKey == null) return;
            try { Application.RemoveMessageFilter(_helpKey); } catch { }
            _helpKey = null;
        }

        // ---------------------------------------------------------------- batch (แปลทั้งโฟลเดอร์)

        public void ShowBatch(IWin32Window owner, IEnumerable<string> files = null)
        {
            using (var f = new BatchForm(this, files))
            {
                if (owner == null) { f.ShowInTaskbar = true; f.StartPosition = FormStartPosition.CenterScreen; }
                f.ShowDialog(owner);
            }
        }

        /// <summary>The Thai Braille Studio app beside this add-in (null when not installed).</summary>
        public static string StudioExe()
        {
            var p = Path.Combine(InstallFolder, "studio", "ThaiBrailleStudio.exe");
            return File.Exists(p) ? p : null;
        }

        /// <summary>From Word: the batch runs in the Thai Braille Studio app, so Word stays free while many files are translated.</summary>
        public void StartBatch(IWin32Window owner)
        {
            var exe = StudioExe();
            if (exe != null) Process.Start(new ProcessStartInfo(exe, "--mode batch --app Word") { UseShellExecute = false });
            else ShowBatch(owner);
        }

        /// <summary>Translates one file for the batch: the BRF, the print text beside it (.brf.tbs) and the volumes of a book.</summary>
        public TranslateResult TranslateFile(string source, string brfPath)
        {
            var snap = new SourceSnapshot { FilePath = source, Title = Path.GetFileName(source), Folder = Path.GetDirectoryName(source) ?? "" };
            var ext = Path.GetExtension(source).ToLowerInvariant();
            if (ext == ".txt") snap.Text = PlainText.ToTranslatorText(PlainText.Read(source));
            else
            {
                var imp = Import(source);
                snap.Text = PlainText.ToTranslatorText(imp.Text);
                snap.Markdown = true;
                if (!string.IsNullOrWhiteSpace(imp.Title)) snap.Title = imp.Title;
            }
            if (snap.Text.Trim().Length == 0) throw new InvalidOperationException("ไม่มีข้อความให้แปล");
            var res = Translate(snap);
            File.WriteAllText(brfPath, res.Brf ?? "", Encoding.ASCII);
            if (!string.IsNullOrEmpty(res.Source)) File.WriteAllText(brfPath + ".tbs", res.Source, new UTF8Encoding(false));
            if (res.Volumes.Count > 1)
                foreach (var v in res.Volumes.Where(v => v.Brf != null))
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(brfPath) ?? "", Path.GetFileNameWithoutExtension(brfPath) + " เล่ม " + v.Number + ".brf"), v.Brf, Encoding.ASCII);
            return res;
        }

        /// <summary>The embosser chosen in the settings, or null (after offering the settings).</summary>
        public bool EnsureEmbosser(IWin32Window owner)
        {
            if (!string.IsNullOrWhiteSpace(_settings.Embosser)) return true;
            MessageBox.Show(owner, "ยังไม่ได้เลือกเครื่องพิมพ์อักษรเบรลล์ — เลือกได้ในหน้าตั้งค่า", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowSettings(owner);
            return !string.IsNullOrWhiteSpace(_settings.Embosser);
        }

        /// <summary>Sends BRF pages to the embosser without asking (the batch asks once for the whole queue).</summary>
        public void SendBrf(string brf, string title, int copies = 1)
        {
            var model = _settings.Model;
            if (model.ThroughDriver)
            {
                var paper = _settings.SelectedPaper;
                float left = (float)Math.Max(0, (paper.WidthMm - paper.Cells * DriverPrinter.CellMm) / 2 + 1);
                float top = (float)Math.Max(0, (paper.HeightMm - paper.Lines * DriverPrinter.LineMm) / 2 + 1);
                var pagesDots = BrfPages.Split(brf).Select(pg => DriverPrinter.BrailleDots(pg.Replace("\r", "").Split('\n')
                    .Select(BrailleEditorForm.FromBrf).ToList(), left, top)).ToList();
                DriverPrinter.Print(_settings.Embosser, title, pagesDots, Math.Max(1, copies));
                return;
            }
            int cells = Math.Max(4, _settings.EffectiveCells), lines = Math.Max(3, _settings.EffectiveLines);
            var job = Embossers.Job(model, brf, cells, lines, _settings.Duplex, Math.Max(1, copies), _settings.Booklet);
            for (int i = 0; i < job.Sends; i++) RawPrinter.Send(_settings.Embosser, title, job.Data);
        }

        // ---------------------------------------------------------------- team corrections (คำแก้ร่วมของทีม)

        public void ShowTeam(IWin32Window owner)
        {
            if (string.IsNullOrWhiteSpace(_settings.TeamFolder))
            {
                using (var d = new FolderBrowserDialog { Description = "เลือกโฟลเดอร์ร่วมของทีม (เช่น โฟลเดอร์แชร์บนเซิร์ฟเวอร์ของมูลนิธิ) ที่เก็บคำแก้ร่วม", ShowNewFolderButton = true })
                {
                    if (d.ShowDialog(owner) != DialogResult.OK) return;
                    _settings.TeamFolder = d.SelectedPath;
                    SettingsStore.Save(_settings);
                }
            }
            using (var f = new TeamForm(this)) f.ShowDialog(owner);
        }

        public void SaveSettingsNow() { SettingsStore.Save(_settings); }

        // ---------------------------------------------------------------- backup (สำรองและนำกลับ)

        public void ShowBackup(IWin32Window owner)
        {
            using (var f = new BackupForm(this)) f.ShowDialog(owner);
        }

        /// <summary>Settings and one's own corrections into a .tbsbackup file. Returns a description.</summary>
        public string BackupTo(string path)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "tbs-backup-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                int n = 0;
                string rules = null;
                try { n = WithService(c => c.ExportRules(tmp)); rules = File.ReadAllText(tmp, Encoding.UTF8); }
                catch (BrailleCoreException) { }   // no corrections store
                var about = "Thai Braille Studio " + (InstalledStamp()?.Describe() ?? "") + "\r\n" +
                            Environment.MachineName + " / " + Environment.UserName + "\r\n" + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                Backup.Write(path, _settings.ToDictionary(), rules, about);
                return string.Format("สำรองการตั้งค่าและคำแก้ {0} คำ ไว้ที่\n{1}", n, path);
            }
            finally { try { File.Delete(tmp); } catch { } }
        }

        /// <summary>A .tbsbackup back: settings (except what belongs to this computer) and the corrections not here yet.</summary>
        public string RestoreFrom(string path)
        {
            var c = Backup.Read(path);
            _settings = AddinSettings.FromDictionary(Backup.Merge(_settings.ToDictionary(), c.Settings));
            SettingsStore.Save(_settings);
            int added = 0;
            if (c.RulesJson != null)
            {
                var tmp = Path.Combine(Path.GetTempPath(), "tbs-restore-" + Guid.NewGuid().ToString("N") + ".json");
                try { File.WriteAllText(tmp, c.RulesJson, new UTF8Encoding(false)); added = WithService(cl => cl.ImportRules(tmp)); }
                finally { try { File.Delete(tmp); } catch { } }
            }
            return string.Format("นำการตั้งค่ากลับมาแล้ว และเพิ่มคำแก้ {0} คำ{1}", added,
                c.About.Length > 0 ? "\n\nข้อมูลสำรองจาก: " + c.About.Replace("\r\n", " · ") : "");
        }

        // ---------------------------------------------------------------- updates (GitHub Releases)

        public sealed class UpdateCheck
        {
            public BuildStamp Installed, Latest;
            public Updates.ReleaseInfo Release;
            public bool Newer;
            public string Error;
        }

        private static WebClient Web()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "ThaiBrailleStudio-Updater";
            return wc;
        }

        /// <summary>Asks GitHub for the newest release (network; call off the UI thread when it should not wait).</summary>
        public static UpdateCheck FindUpdate()
        {
            var u = new UpdateCheck { Installed = InstalledStamp() };
            try
            {
                using (var wc = Web())
                {
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    u.Release = Updates.PickRelease(wc.DownloadString(Updates.ReleasesApi));
                    if (u.Release == null) return u;
                    wc.Headers[HttpRequestHeader.UserAgent] = "ThaiBrailleStudio-Updater";
                    wc.Headers[HttpRequestHeader.Accept] = "application/octet-stream";
                    u.Latest = BuildStamp.Parse(wc.DownloadString(u.Release.StampUrl));
                }
                u.Newer = Updates.IsNewer(u.Installed, u.Latest);
            }
            catch (Exception ex) { u.Error = ex.GetBaseException().Message; }
            return u;
        }

        /// <summary>"ตรวจหารุ่นใหม่": checks now and shows the result.</summary>
        public void CheckForUpdates(IWin32Window owner)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            UpdateCheck u;
            try { u = FindUpdate(); } finally { Cursor.Current = old; }
            RememberCheck();
            if (u.Error != null)
            {
                MessageBox.Show(owner, "ตรวจหารุ่นใหม่ไม่ได้: " + u.Error + "\n\nตรวจการเชื่อมต่ออินเทอร์เน็ต หรือดาวน์โหลดเองที่\n" + Updates.ReleasesPage,
                    Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!u.Newer)
            {
                MessageBox.Show(owner, "Thai Braille Studio ที่ติดตั้งอยู่เป็นรุ่นล่าสุดแล้ว\n\n" + (u.Installed?.Describe() ?? ""), Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var f = new UpdateForm(this, u)) f.ShowDialog(owner);
        }

        private void RememberCheck()
        {
            try { _settings.LastUpdateCheck = DateTime.Today.ToString("yyyy-MM-dd"); SettingsStore.Save(_settings); } catch { }
        }

        private Timer _updateTimer;

        /// <summary>Once a week (settings: ตรวจหารุ่นใหม่อัตโนมัติ), a minute after starting: asks GitHub in the background
        /// and, when there is a newer version, offers to install it. Call on the UI thread.</summary>
        public void CheckForUpdatesInBackground(Func<IWin32Window> owner, int delayMs = 60000)
        {
            if (!_settings.AutoUpdate || !Updates.Due(_settings.LastUpdateCheck, DateTime.Today) || _updateTimer != null) return;
            Task<UpdateCheck> task = null;
            _updateTimer = new Timer { Interval = Math.Max(1000, delayMs) };
            _updateTimer.Tick += (s, e) =>
            {
                if (task == null) { task = Task.Run(() => FindUpdate()); _updateTimer.Interval = 1000; return; }
                if (!task.IsCompleted) return;
                _updateTimer.Stop(); _updateTimer.Dispose(); _updateTimer = null;
                var u = task.Result;
                if (u.Error != null) return;          // offline: try again another day
                RememberCheck();
                if (!u.Newer) return;
                try
                {
                    if (MessageBox.Show(owner(), "มี Thai Braille Studio รุ่นใหม่\n\n" + u.Latest.Describe() + "\n(ที่ติดตั้งอยู่: " +
                            (u.Installed?.Describe() ?? "ไม่ทราบรุ่น") + ")\n\nดูรายละเอียดและติดตั้งเลยไหม?", Caption,
                            MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        using (var f = new UpdateForm(this, u)) f.ShowDialog(owner());
                }
                catch (Exception ex) { ShowError(ex); }
            };
            _updateTimer.Start();
        }

        /// <summary>Downloads the release zip, checks its SHA-256 against latest.json, unpacks it and starts its installer,
        /// which waits until Word, Notepad++ and Thai Braille Studio are closed. Returns the folder it was unpacked to.</summary>
        public static async Task<string> DownloadUpdate(UpdateCheck u, IProgress<int> progress)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ThaiBrailleStudio-update-" + (u.Latest.ShortCommit.Length > 0 ? u.Latest.ShortCommit : u.Latest.Version));
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, Path.GetFileName(new Uri(u.Release.ZipUrl).LocalPath));
            using (var wc = Web())
            {
                wc.DownloadProgressChanged += (s, e) => progress?.Report(e.ProgressPercentage);
                await wc.DownloadFileTaskAsync(new Uri(u.Release.ZipUrl), zip);
            }
            var hash = Updates.Sha256Of(zip);
            if (u.Latest.Sha256.Length == 0 || !string.Equals(hash, u.Latest.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ไฟล์ที่ดาวน์โหลดไม่ตรงกับที่ประกาศไว้ (SHA-256) จึงไม่ติดตั้ง — ลองใหม่อีกครั้ง หรือดาวน์โหลดเองที่ " + Updates.ReleasesPage);
            var pkg = Path.Combine(dir, "package");
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, pkg);
            if (!File.Exists(Path.Combine(pkg, "install.ps1"))) throw new InvalidOperationException("ไม่พบตัวติดตั้งในไฟล์ที่ดาวน์โหลด");
            return pkg;
        }

        /// <summary>Starts install.ps1 of an unpacked package for this install (per user or all users).</summary>
        public static void StartInstaller(string pkg)
        {
            var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            bool allUsers = InstallFolder.StartsWith(pf, StringComparison.OrdinalIgnoreCase)
                || InstallFolder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);
            var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var args = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(pkg, "install.ps1") + "\" -Gui -WaitForApps -Package \"" + pkg + "\"" +
                       " -Target \"" + InstallFolder + "\"" + (allUsers ? " -AllUsers" : "") +
                       (Directory.Exists(Path.Combine(InstallFolder, "setup")) ? " -NoAppsEntry" : "");   // installed from the MSI: it keeps its own Apps entry
            Process.Start(new ProcessStartInfo(ps, args) { UseShellExecute = true, Verb = allUsers ? "runas" : "" });
        }
    }
}
