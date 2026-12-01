using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin;
using ThaiBraille.WordAddin.Logic;
using ThaiBraille.WordAddin.UI;

namespace ThaiBraille.Studio
{
    /// <summary>
    /// ThaiBrailleStudio.exe [file]                         open a text file (Notepad, "Send to", Start menu)
    /// ThaiBrailleStudio.exe --input f --mode m [options]   used by the Notepad++ plugin
    ///   --mode preview | correct | emboss | save-brf | save-pef | ink | settings | about | selftest
    ///          batch [--input folder] | team | update | help | backup|restore [--input file.tbsbackup]
    ///   --title name   --source original-file-path   --word w   --owner hwnd   --result file
    /// In preview mode "goto START LENGTH" (UTF-16 offsets into the input text) is written to --result
    /// when the user presses Enter on a braille cell.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var o = Options.Parse(args);
            IWin32Window owner = o.Owner != IntPtr.Zero ? new Win32Window(o.Owner) : null;
            using (var host = new StudioHost(owner) { App = o.App })
            {
                if (o.Mode != "selftest") host.UpdateOcrInBackground();
                // once a week: a newer version on GitHub Releases? (offered while a window of this program is open)
                if (o.Mode != "selftest" && o.Mode != "backup" && o.Mode != "restore" && o.Result == null)
                    try { host.CheckForUpdatesInBackground(() => Form.ActiveForm ?? owner, 20000); } catch { }
                try { return Run(host, o, owner); }
                catch (Exception ex)
                {
                    if (o.Mode == "selftest") { Write(o.Result, "FAIL " + ex); return 1; }
                    host.ShowError(ex);
                    return 1;
                }
            }
        }

        private static int Run(StudioHost host, Options o, IWin32Window owner)
        {
            switch (o.Mode)
            {
                case "settings": host.ShowSettings(owner); return 0;
                case "about": host.ShowAbout(owner, "Thai Braille Studio"); return 0;
                case "book": host.ShowBook(owner, null); return 0;
                case "editor":   // the braille editor: a .brf/.pef/.txt file, or a new document
                    host.ShowEditor(owner, o.Input != null && File.Exists(o.Input) ? Path.GetFullPath(o.Input) : null);
                    return 0;   // Notepad++, Notepad: book settings kept in the settings
                case "selftest": Write(o.Result, SelfTest(host)); return 0;
                case "batch":    // แปลและพิมพ์ทั้งโฟลเดอร์: files or a folder given, or chosen in the window
                    host.ShowBatch(owner, o.Input != null ? new[] { Path.GetFullPath(o.Input) } : null);
                    return 0;
                case "team": host.ShowTeam(owner); return 0;
                case "update": host.CheckForUpdates(owner); return 0;
                case "help": host.ShowHelp(owner); return 0;
                case "backup":
                case "restore":
                    // with --input: no questions (for setting up many computers: ThaiBrailleStudio.exe --mode restore --input lab.tbsbackup)
                    if (o.Input == null) { host.ShowBackup(owner); return 0; }
                    var said = o.Mode == "backup" ? host.BackupTo(Path.GetFullPath(o.Input)) : host.RestoreFrom(Path.GetFullPath(o.Input));
                    if (o.Result != null) Write(o.Result, said); else MessageBox.Show(owner, said, BrailleHost.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                case "report":
                {
                    // Notepad++ and the Start menu: --input holds the selected text (may be absent).
                    var text = o.Input != null && File.Exists(o.Input) ? File.ReadAllText(o.Input) : null;
                    host.ReportProblem(owner, "", string.IsNullOrWhiteSpace(text) ? null : text, null);
                    return 0;
                }
                case "header":
                {
                    // Notepad++: --input holds the text before the cursor; the result is "insert [[หัวกระดาษ …]]".
                    var before = o.Input != null && File.Exists(o.Input) ? File.ReadAllText(o.Input) : "";
                    var suggested = RunningHeadForm.LastRunningHead(before, before.Length) ?? host.Settings.RunningHead;
                    var marker = RunningHeadForm.Ask(owner, suggested);
                    if (marker != null) Write(o.Result, "insert " + marker);
                    return 0;
                }
                case "tactile":
                {
                    // ภาพนูน: from Notepad++ (--result: "insert [[ภาพนูน …]]") or the Start menu (no document).
                    string marker = null;
                    host.ShowTactile(owner, o.Result != null ? new Action<string>(m => marker = m) : null);
                    if (marker != null) Write(o.Result, "insert " + marker);
                    return 0;
                }
                case "printpage":
                {
                    // Notepad++: --input holds the text before the cursor; the result is "insert [[หน้า n]]".
                    var before = o.Input != null && File.Exists(o.Input) ? File.ReadAllText(o.Input) : "";
                    var marker = ThaiBraille.WordAddin.UI.PrintPageForm.Ask(owner, ThaiBraille.WordAddin.Logic.KeyShortcut.NextPrintPage(before, before.Length));
                    if (marker != null) Write(o.Result, "insert " + marker);
                    return 0;
                }
            }

            if (o.Input == null)
            {
                using (var d = new OpenFileDialog
                {
                    Title = "เลือกเอกสารที่จะแปลเป็นอักษรเบรลล์",
                    Filter = "อักษรเบรลล์ → ตัวพิมพ์ (*.brf;*.pef)|*.brf;*.pef|เอกสารทั้งหมด|*.txt;*.md;*.markdown;*.html;*.htm;*.xhtml;*.epub;*.docx;*.pdf;ncc.html;*.opf;*.xml;*.zip;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp|" +
                             "ข้อความ (*.txt;*.md)|*.txt;*.md;*.markdown|PDF (*.pdf)|*.pdf|EPUB (*.epub)|*.epub|Word (*.docx)|*.docx|" +
                             "DAISY (ncc.html, *.opf, *.zip)|ncc.html;*.opf;*.zip|เว็บเพจ (*.html)|*.html;*.htm;*.xhtml|" +
                             "ภาพสแกน (OCR)|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp|ทุกไฟล์ (*.*)|*.*",
                })
                {
                    if (d.ShowDialog(owner) != DialogResult.OK) return 0;
                    o.Input = d.FileName;
                    o.Source = d.FileName;
                }
            }
            var ext = Path.GetExtension(o.Input).ToLowerInvariant();
            if (ext == ".brf" || ext == ".pef")
            {
                // braille file → print: written beside the original (or to the temp folder) and opened in the text editor
                var back = host.BackTranslateDetailed(Path.GetFullPath(o.Input));
                // words that read both as Thai and as English: the person chooses (not when another program waits for the result)
                var text = o.Result == null ? host.CheckBackReading(owner, back) : back.Text;
                var name = Path.GetFileNameWithoutExtension(o.Input) + " (ตัวพิมพ์).txt";
                string outPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.Input)) ?? "", name);
                try { File.WriteAllText(outPath, text + Environment.NewLine, new UTF8Encoding(true)); }
                catch (Exception) { outPath = Path.Combine(Path.GetTempPath(), name); File.WriteAllText(outPath, text + Environment.NewLine, new UTF8Encoding(true)); }
                if (o.Result != null) Write(o.Result, "file " + outPath);
                else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(outPath) { UseShellExecute = true });
                return 0;
            }
            var snap = new SourceSnapshot
            {
                FilePath = o.Source ?? "",
                Title = o.Title ?? Path.GetFileName(o.Source ?? o.Input),
            };
            if (IsDocument(o.Input))
            {
                // PDF, EPUB, DAISY, DOCX, HTML, Markdown, images: imported by the translator service (OCR as set in the settings).
                var imp = host.Import(Path.GetFullPath(o.Input));
                snap.Text = PlainText.ToTranslatorText(imp.Text);
                snap.Markdown = true;
                if (o.Title == null && !string.IsNullOrWhiteSpace(imp.Title)) snap.Title = imp.Title;
                if (imp.Warnings.Count > 0 && o.Mode != "selftest")
                    MessageBox.Show(owner, imp.Format + ": " + imp.Title + "\n\n" + string.Join("\n", imp.Warnings), BrailleHost.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else snap.Text = PlainText.ToTranslatorText(PlainText.Read(o.Input));
            if (!string.IsNullOrEmpty(o.Source)) snap.Folder = Path.GetDirectoryName(o.Source) ?? "";

            if (o.Mode == "correct")
            {
                if (host.Correct(owner, snap, (o.Word ?? "").Trim()))
                    MessageBox.Show(owner, "บันทึกคำแก้แล้ว จะใช้ในการแปลครั้งต่อไป", BrailleHost.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (snap.Text.Trim().Length == 0) throw new InvalidOperationException("ไม่มีข้อความให้แปล");
            var res = host.Translate(snap);
            switch (o.Mode)
            {
                case "emboss": host.Emboss(owner, res, snap.Title); return 0;
                case "save-brf": host.Save(owner, res, "brf", snap); return 0;
                case "save-pef": host.Save(owner, res, "pef", snap); return 0;
                case "ink": host.InkPrint(snap, res); return 0;
            }

            // preview
            while (true)
            {
                PreviewAction action; int start, length; TranslateResult last;
                using (var f = new PreviewForm(host, snap, res))
                {
                    if (owner == null) { f.ShowInTaskbar = true; f.StartPosition = FormStartPosition.CenterScreen; }
                    f.ShowDialog(owner);
                    action = f.ChosenAction; start = f.GoToStart; length = f.GoToLength; last = f.Result;
                }
                res = last;
                if (action == PreviewAction.InkPrint) { host.InkPrint(snap, res); return 0; }
                if (action != PreviewAction.GoToSource) return 0;
                if (o.Result != null)
                {
                    Write(o.Result, string.Format(CultureInfo.InvariantCulture, "goto {0} {1}", start, length));
                    return 0;
                }
                // Standalone: tell where the word is (Notepad: Ctrl+G goes to a line), then return to the preview.
                var lc = PlainText.LineColumn(snap.Text, start);
                MessageBox.Show(owner, string.Format("คำนี้อยู่ที่บรรทัด {0} อักษรที่ {1} ของ {2}", lc.Item1, lc.Item2, snap.Title),
                    BrailleHost.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private static readonly string[] DocumentExtensions =
        {
            ".md", ".markdown", ".html", ".htm", ".xhtml", ".epub", ".docx", ".pdf", ".opf", ".xml", ".zip",
            ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp", ".gif", ".webp", ".jp2",
        };

        private static bool IsDocument(string path)
        {
            if (Directory.Exists(path)) return true;
            return Array.IndexOf(DocumentExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        private static string SelfTest(StudioHost host)
        {
            var sb = new StringBuilder();
            var snap = new SourceSnapshot { Text = PlainText.ToTranslatorText("อักษรเบรลล์ไทย\r\nบรรทัดที่สอง"), Title = "selftest.txt" };
            var res = host.Translate(snap);
            if (res.PageCount < 1 || string.IsNullOrEmpty(res.Brf)) throw new Exception("translate");
            sb.AppendLine("ok  translate " + res.PageCount + " page(s)");
            var job = Embossers.Job(Embossers.Find("index-everest-d-v5"), res.Brf, host.Settings.EffectiveCells, host.Settings.EffectiveLines, true, 2);
            if (job.Sends != 1 || job.Data[0] != 0x1b) throw new Exception("index job");
            sb.AppendLine("ok  Index V5 job " + job.Data.Length + " bytes");
            if (!BrailleHost.BuildInkRtf(snap, res, host.Settings).StartsWith("{\\rtf1")) throw new Exception("rtf");
            sb.AppendLine("ok  ink RTF");
            var html = Path.Combine(Path.GetTempPath(), "tbs-selftest-" + Guid.NewGuid().ToString("N") + ".html");
            File.WriteAllText(html, "<html><body><h1>หัวเรื่อง</h1><p>เนื้อความ</p></body></html>", new UTF8Encoding(false));
            var imp = host.Import(html);
            File.Delete(html);
            if (imp.Text != "# หัวเรื่อง\nเนื้อความ") throw new Exception("import: " + imp.Text);
            sb.AppendLine("ok  import HTML through the service");
            var rep = host.BuildReport("ทดสอบระบบแจ้งปัญหา", "", "อักษรเบรลล์ไทย", null);
            if (!rep["body"].Contains("อักษรเบรลล์ไทย") || !rep["body"].Any(ch => ch > (char)0x2800 && ch <= (char)0x28FF) || !rep["gmail"].StartsWith("https://mail.google.com/")
                || !rep["mailto"].StartsWith("mailto:9peera@gmail.com") || !File.Exists(rep["file"]) || rep["body"].IndexOf("ApiKey", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception("report: " + rep["body"]);
            File.Delete(rep["file"]);
            sb.AppendLine("ok  problem report (" + rep["body"].Length + " chars)");
            var brf = Path.Combine(Path.GetTempPath(), "tbs-selftest-" + Guid.NewGuid().ToString("N") + ".brf");
            File.WriteAllText(brf, res.Brf, Encoding.ASCII);
            var back = host.BackTranslate(brf);
            File.Delete(brf);
            if (back.Replace("\n", "").Replace(" ", "") != "อักษรเบรลล์ไทยบรรทัดที่สอง") throw new Exception("back-translate: " + back);
            sb.AppendLine("ok  BRF back to print");
            // English inside Thai: read back by the word lists; ambiguous words listed for checking
            var mixed = host.Translate(new SourceSnapshot { Text = "ประชุม online กับ Peera ที่ Bangkok", Title = "mixed.txt" });
            var brf2 = Path.Combine(Path.GetTempPath(), "tbs-selftest-" + Guid.NewGuid().ToString("N") + ".brf");
            File.WriteAllText(brf2, mixed.Brf, Encoding.ASCII);
            var mixedBack = host.BackTranslateDetailed(brf2);
            File.WriteAllText(brf2 + ".tbs", mixed.Source ?? "", new UTF8Encoding(false));
            var exact = host.BackTranslateDetailed(brf2);
            File.Delete(brf2); File.Delete(brf2 + ".tbs");
            if (!mixedBack.Text.Contains("online") || !mixedBack.Text.Contains("Bangkok")) throw new Exception("English back: " + mixedBack.Text);
            if (exact.FromSource < 1 || !exact.Text.Contains("Peera")) throw new Exception("source kept with BRF: " + exact.Text);
            var rv = new BackResult { Text = "กด Enter แล้ว กด", Reviews = { new BackReview { Cells = "⠛⠙", Text = "กด", Alternative = "good" }, new BackReview { Cells = "⠛⠙", Text = "กด", Alternative = "good" } } };
            if (BackReviewForm.Apply(rv, new[] { rv.Reviews[1] }) != "กด Enter แล้ว good") throw new Exception("review apply");
            sb.AppendLine("ok  English inside Thai read back: " + mixedBack.Text + " | from kept source " + exact.FromSource + "/" + exact.Lines);
            // ภาพนูน: a JPEG (read by System.Drawing, as the tool does) → PNG → braille cells and a high-resolution page
            var jpg = Path.Combine(Path.GetTempPath(), "tbs-selftest-" + Guid.NewGuid().ToString("N") + ".png");
            using (var bmp = new System.Drawing.Bitmap(200, 120))
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.White);
                g.FillRectangle(System.Drawing.Brushes.Black, 20, 20, 60, 60);
                g.DrawEllipse(new System.Drawing.Pen(System.Drawing.Color.Black, 3), 110, 20, 70, 70);
                bmp.Save(jpg, System.Drawing.Imaging.ImageFormat.Png);
            }
            var cellsG = host.GraphicCells(new Dictionary<string, object> { { "path", jpg }, { "cells", 30 }, { "lines", 12 } });
            if (cellsG.Lines.Count < 3 || !cellsG.Lines.Any(l => l.Contains('\u283F'))) throw new Exception("graphic.cells: " + string.Join("|", cellsG.Lines));
            var pageG = host.GraphicPage(new Dictionary<string, object> { { "path", jpg }, { "title", "ภาพ" }, { "pitchMm", 2.0 } });
            if (pageG.Dots.Count < 50 || !pageG.Dots.Any(d => d.Braille)) throw new Exception("graphic.page " + pageG.Dots.Count);
            var testG = host.GraphicPage(new Dictionary<string, object> { { "test", true } });
            File.Delete(jpg);
            sb.AppendLine("ok  tactile graphic: " + cellsG.Lines.Count + " braille lines, " + pageG.Dots.Count + " dots, test page " + testG.Dots.Count + " dots");
            // แปลทั้งโฟลเดอร์: two files into an output folder, the list kept for another day, a page range for reprinting
            var bdir = Path.Combine(Path.GetTempPath(), "tbs-selftest-batch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(bdir);
            try
            {
                File.WriteAllText(Path.Combine(bdir, "หนึ่ง.txt"), "บทที่หนึ่ง\r\nเนื้อหา", new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(bdir, "สอง.md"), "# บทที่สอง\n\nเนื้อหา", new UTF8Encoding(false));
                var outDir = Path.Combine(bdir, "out"); Directory.CreateDirectory(outDir);
                var taken = new List<string>();
                var items = BatchList.FilesIn(bdir, false).Select(f => new BatchItem { Source = f, Brf = BatchList.OutputFor(f, outDir, taken) }).ToList();
                if (items.Count != 2) throw new Exception("batch files: " + items.Count);
                foreach (var it in items) { it.Pages = host.TranslateFile(it.Source, it.Brf).PageCount; it.Status = "แปลแล้ว"; }
                items[0].Printed = "2-"; items[0].PrintedAt = "2026-12-01 09:00";
                BatchList.Save(outDir, items);
                var again = BatchList.Load(outDir);
                var brfText = File.ReadAllText(items[1].Brf, Encoding.ASCII);
                if (again.Count != 2 || again[0].Printed != "2-" || !File.Exists(items[0].Brf + ".tbs") || BrfPages.Split(brfText).Count != items[1].Pages)
                    throw new Exception("batch list");
                sb.AppendLine("ok  batch: " + string.Join(", ", items.Select(i => Path.GetFileName(i.Brf) + " " + i.Pages + " page(s)")));
                // backup and restore (the same settings back: nothing changes on this computer)
                var bk = Path.Combine(bdir, "a" + Backup.Extension);
                var before = string.Join("|", host.Settings.ToDictionary().OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
                host.BackupTo(bk);
                host.RestoreFrom(bk);
                var after = string.Join("|", host.Settings.ToDictionary().OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
                if (before != after) throw new Exception("backup round trip changed settings");
                sb.AppendLine("ok  backup and restore (.tbsbackup)");
            }
            finally { try { Directory.Delete(bdir, true); } catch { } }
            var stamp = BrailleHost.InstalledStamp();
            sb.AppendLine("version " + (stamp?.Describe() ?? "(no version.json)") + ", manual " + (BrailleHost.ManualPath() ?? "(online)"));
            sb.AppendLine("server " + BrailleHost.FindServer(host.Settings));
            host.ShutdownService();
            return sb.ToString();
        }

        private static void Write(string path, string text)
        {
            if (string.IsNullOrEmpty(path)) return;
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private sealed class Options
        {
            public string Input, Source, Title, Word, Result, Mode = "preview", App;
            public IntPtr Owner;

            public static Options Parse(string[] args)
            {
                var o = new Options();
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    Func<string> next = () => i + 1 < args.Length ? args[++i] : "";
                    switch (a)
                    {
                        case "--input": o.Input = next(); break;
                        case "--source": o.Source = next(); break;
                        case "--title": o.Title = next(); break;
                        case "--word": o.Word = next(); break;
                        case "--result": o.Result = next(); break;
                        case "--mode": o.Mode = next(); break;
                        case "--app": o.App = next(); break;
                        case "--owner":
                            long h; if (long.TryParse(next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) o.Owner = new IntPtr(h);
                            break;
                        default:
                            if (!a.StartsWith("--") && o.Input == null) { o.Input = a; o.Source = a; }
                            break;
                    }
                }
                if (o.Source == "") o.Source = null;
                return o;
            }
        }
    }
}
