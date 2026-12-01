using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;
using ThaiBraille.Client;
using ThaiBraille.WordAddin.Logic;
using ThaiBraille.WordAddin.UI;

namespace ThaiBraille.WordAddin
{
    /// <summary>Word host. Word's object model is used late-bound (dynamic), so no PIAs are needed.</summary>
    public sealed class AddinController : BrailleHost
    {
        public const string DocVariable = "ThaiBrailleStudio.Rules";

        private readonly dynamic _app;

        public AddinController(object application) { _app = application; }

        public override IWin32Window Owner()
        {
            try { int h = _app.ActiveWindow.Hwnd; return new Win32Window(new IntPtr(h)); }
            catch { return null; }
        }

        protected override void Status(string text)
        {
            try { _app.StatusBar = text; } catch { }
        }

        private SourceSnapshot Capture()
        {
            dynamic doc;
            try { doc = _app.ActiveDocument; }
            catch { throw new InvalidOperationException("ยังไม่มีเอกสารที่เปิดอยู่"); }
            dynamic sel = _app.Selection;
            int s = sel.Start, e = sel.End;
            dynamic range = e > s ? sel.Range : doc.Content;
            var snap = new SourceSnapshot
            {
                Document = doc, BaseStart = (int)range.Start, Text = WordText.Normalize((string)range.Text),
                Title = (string)doc.Name, WholeDocument = e <= s,
            };
            try { snap.Folder = (string)doc.Path; } catch { }
            if (snap.Text.Trim().Length == 0) throw new InvalidOperationException("ไม่มีข้อความให้แปล");
            if (Settings.UseWordStyles)
                try { snap.Styles = ParagraphStyles(doc, range, snap); } catch { snap.Styles = null; }
            try { snap.Tables = WordTables(range, snap); } catch { snap.Tables = null; }
            try { snap.Notes = WordNotes(doc, snap); } catch { snap.Notes = null; }
            return snap;
        }

        /// <summary>Tables in the range: their region and each cell's text (offsets in the captured text).</summary>
        private static List<Dictionary<string, object>> WordTables(dynamic range, SourceSnapshot snap)
        {
            var list = new List<Dictionary<string, object>>();
            int count = (int)range.Tables.Count;
            for (int t = 1; t <= count; t++)
            {
                dynamic table = range.Tables[t];
                dynamic tr = table.Range;
                var rows = new SortedDictionary<int, List<object>>();
                foreach (dynamic cell in tr.Cells)
                {
                    dynamic cr = cell.Range;
                    int s = (int)cr.Start - snap.BaseStart, e = (int)cr.End - 1 - snap.BaseStart;   // without the end-of-cell mark
                    int row = (int)cell.RowIndex;
                    if (!rows.ContainsKey(row)) rows[row] = new List<object>();
                    rows[row].Add(new List<object> { Math.Max(0, s), Math.Max(0, e - s) });
                }
                // the first row is taken as the column headings (Word marks it only when "Repeat as header row" is on)
                bool header = true;
                int start = (int)tr.Start - snap.BaseStart, end = (int)tr.End - snap.BaseStart;
                if (start < 0 || end > snap.Text.Length) continue;
                list.Add(new Dictionary<string, object>
                {
                    { "start", start }, { "length", end - start }, { "header", header },
                    { "rows", rows.Values.Cast<object>().ToList() },
                });
            }
            return list.Count == 0 ? null : list;
        }

        /// <summary>Footnotes and endnotes whose reference is in the captured text.</summary>
        private static List<Dictionary<string, object>> WordNotes(dynamic doc, SourceSnapshot snap)
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var collection in new[] { doc.Footnotes, doc.Endnotes })
            {
                if (collection == null) continue;
                foreach (dynamic note in collection)
                {
                    int at = (int)note.Reference.Start - snap.BaseStart;
                    if (at < 0 || at > snap.Text.Length) continue;
                    var text = WordText.Normalize((string)note.Range.Text).Replace('\n', ' ').Trim();
                    if (text.Length > 0) list.Add(new Dictionary<string, object> { { "at", at }, { "text", text } });
                }
            }
            return list.Count == 0 ? null : list;
        }

        /// <summary>Heading levels, lists and quotes from Word's paragraph styles (one per line of the text).</summary>
        private static List<string> ParagraphStyles(dynamic doc, dynamic range, SourceSnapshot snap)
        {
            string quote1 = null, quote2 = null, block = null;
            try { quote1 = (string)doc.Styles[-181].NameLocal; } catch { }   // wdStyleQuote
            try { quote2 = (string)doc.Styles[-182].NameLocal; } catch { }   // wdStyleIntenseQuote
            try { block = (string)doc.Styles[-85].NameLocal; } catch { }     // wdStyleBlockQuotation
            var paras = new List<WordStyles.Para>();
            foreach (dynamic p in range.Paragraphs)
            {
                dynamic r = p.Range;
                var wp = new WordStyles.Para { Start = (int)r.Start - snap.BaseStart, Outline = (int)p.OutlineLevel };
                try { wp.ListType = (int)r.ListFormat.ListType; wp.ListLevel = (int)r.ListFormat.ListLevelNumber; } catch { }
                try
                {
                    string name = (string)((dynamic)p.Style).NameLocal;
                    wp.Quote = name == quote1 || name == quote2 || name == block;
                }
                catch { }
                paras.Add(wp);
            }
            return WordStyles.Build(snap.Text, paras);
        }

        /// <summary>หนังสือ from the ribbon: cover, contents and volumes of the active document.</summary>
        public void BookSettingsForDocument()
        {
            SourceSnapshot snap;
            try { snap = Capture(); }
            catch { snap = null; }
            if (ShowBook(Owner(), snap)) Status("บันทึกการตั้งค่าหนังสือไว้ในเอกสารแล้ว");
        }

        private const string BookVariable = "ThaiBrailleStudio.Book";

        /// <summary>Word keeps the book settings inside the document (a document variable), so each book has its own.</summary>
        public override BookSettings LoadBook(SourceSnapshot snap)
        {
            if (snap != null && snap.Document != null)
                try
                {
                    dynamic doc = snap.Document;
                    foreach (dynamic v in doc.Variables)
                        if ((string)v.Name == BookVariable) return BookSettings.Parse((string)v.Value);
                    return new BookSettings();
                }
                catch { }
            return base.LoadBook(snap);
        }

        public override void SaveBook(SourceSnapshot snap, BookSettings book)
        {
            if (snap != null && snap.Document != null)
                try
                {
                    dynamic doc = snap.Document;
                    try { doc.Variables[BookVariable].Delete(); } catch { }
                    doc.Variables.Add(BookVariable, book.Serialize());
                    return;
                }
                catch { }
            base.SaveBook(snap, book);
        }

        public void TranslateAndPreview()
        {
            var snap = Capture();
            var res = Translate(snap);
            PreviewAction action; int start, length; TranslateResult last;
            using (var f = new PreviewForm(this, snap, res))
            {
                f.ShowDialog(Owner());
                action = f.ChosenAction; start = f.GoToStart; length = f.GoToLength; last = f.Result;
            }
            if (action == PreviewAction.GoToSource) GoTo(snap, start, length);
            else if (action == PreviewAction.InkPrint) InkPrint(snap, last);
        }

        public void GoTo(SourceSnapshot snap, int start, int length)
        {
            if (start < 0) return;
            dynamic doc = snap.Document;
            dynamic r = doc.Range(snap.BaseStart + start, snap.BaseStart + start + Math.Max(0, length));
            r.Select();
            try { doc.Activate(); } catch { }
        }

        public override string AppName
        {
            get { try { return "Microsoft Word " + (string)_app.Version + " (build " + (string)_app.Build + ")"; } catch { return "Microsoft Word"; } }
        }

        public override string DocumentTitle(SourceSnapshot snap)
        {
            try { dynamic doc = snap.Document ?? _app.ActiveDocument; return (string)doc.BuiltInDocumentProperties["Title"].Value; }
            catch { return null; }
        }

        /// <summary>Inserts [[หัวกระดาษ …]] at the cursor: the running head from the next braille page on.</summary>
        public void InsertRunningHead()
        {
            dynamic doc;
            try { doc = _app.ActiveDocument; } catch { throw new InvalidOperationException("ยังไม่มีเอกสารที่เปิดอยู่"); }
            dynamic sel = _app.Selection;
            int at = (int)sel.Start;
            string before = "";
            try { before = (string)doc.Range(0, at).Text ?? ""; } catch { }
            var suggested = UI.RunningHeadForm.LastRunningHead(before, before.Length);
            if (string.IsNullOrEmpty(suggested)) suggested = string.IsNullOrWhiteSpace(_settings.RunningHead) ? DocumentTitle(new SourceSnapshot { Document = doc }) : _settings.RunningHead;
            var marker = UI.RunningHeadForm.Ask(Owner(), suggested);
            if (marker == null) return;
            dynamic r = doc.Range(at, at);
            r.InsertAfter(marker);
            sel.SetRange((int)r.End, (int)r.End);
            Status("แทรก " + marker + " แล้ว");
        }

        /// <summary>ภาพนูน: the tool inserts [[ภาพนูน …]] as a paragraph of its own at the cursor.</summary>
        public void TactileGraphics()
        {
            dynamic doc = null;
            try { doc = _app.ActiveDocument; } catch { }
            ShowTactile(Owner(), doc == null ? null : new Action<string>(marker =>
            {
                dynamic sel = _app.Selection;
                int at = (int)sel.Start;
                dynamic r = doc.Range(at, at);
                // its own paragraph: a break before it unless at a paragraph start, and one after it
                string before = at > 0 ? (string)doc.Range(at - 1, at).Text : "\r";
                r.InsertAfter((before == "\r" ? "" : "\r") + marker + "\r");
                sel.SetRange((int)r.End, (int)r.End);
                Status("แทรกภาพนูนแล้ว: " + marker);
            }));
        }

        /// <summary>"แจ้งปัญหา" from the ribbon: the selected text (if any) is attached with its braille.</summary>
        public void ReportProblem()
        {
            string text = null;
            try
            {
                dynamic sel = _app.Selection;
                if ((int)sel.End > (int)sel.Start) text = PlainText.ToTranslatorText((string)sel.Text ?? "");
            }
            catch { }
            ReportProblem(Owner(), "", text, null);
        }

        /// <summary>Inserts [[หน้า n]] at the cursor; n = the page after the last marker above the cursor.</summary>
        public void InsertPrintPage()
        {
            dynamic doc;
            try { doc = _app.ActiveDocument; } catch { throw new InvalidOperationException("ยังไม่มีเอกสารที่เปิดอยู่"); }
            dynamic sel = _app.Selection;
            int at = (int)sel.Start;
            string before = "";
            try { before = (string)doc.Range(0, at).Text ?? ""; } catch { }
            var marker = UI.PrintPageForm.Ask(Owner(), KeyShortcut.NextPrintPage(before, before.Length));
            if (marker == null) return;
            dynamic r = doc.Range(at, at);
            r.InsertAfter(marker);
            sel.SetRange((int)r.End, (int)r.End);
            Status("แทรก " + marker + " แล้ว");
        }

        public void CorrectSelectedWord()
        {
            dynamic doc;
            try { doc = _app.ActiveDocument; } catch { throw new InvalidOperationException("ยังไม่มีเอกสารที่เปิดอยู่"); }
            string word = "";
            try
            {
                dynamic sel = _app.Selection;
                word = (int)sel.End > (int)sel.Start ? (string)sel.Text : (string)sel.Words.Item(1).Text;
            }
            catch { }
            bool saved = Correct(Owner(), new SourceSnapshot { Document = (object)doc, Title = (string)doc.Name }, WordText.Normalize(word).Trim());
            if (saved)
                MessageBox.Show(Owner(), "บันทึกคำแก้แล้ว จะใช้ในการแปลครั้งต่อไป", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public override List<Dictionary<string, object>> LoadDocRules(SourceSnapshot snap) { return LoadDocumentRules(snap.Document); }
        public override void SaveDocRules(SourceSnapshot snap, List<Dictionary<string, object>> rules) { SaveDocumentRules(snap.Document, rules); }

        /// <summary>Document corrections travel with the .docx as a document variable (JSON).</summary>
        public static List<Dictionary<string, object>> LoadDocumentRules(object document)
        {
            var list = new List<Dictionary<string, object>>();
            if (document == null) return list;
            dynamic doc = document;
            try
            {
                int n = doc.Variables.Count;
                for (int i = 1; i <= n; i++)
                {
                    dynamic v = doc.Variables.Item(i);
                    if ((string)v.Name != DocVariable) continue;
                    var arr = MiniJson.Parse((string)v.Value) as List<object>;
                    if (arr != null) list.AddRange(arr.OfType<Dictionary<string, object>>());
                }
            }
            catch { }
            return list;
        }

        public static void SaveDocumentRules(object document, List<Dictionary<string, object>> rules)
        {
            dynamic doc = document;
            var json = MiniJson.Write(rules.Cast<object>().ToList());
            int n = doc.Variables.Count;
            for (int i = 1; i <= n; i++)
            {
                dynamic v = doc.Variables.Item(i);
                if ((string)v.Name == DocVariable) { v.Value = json; return; }
            }
            doc.Variables.Add(DocVariable, json);
        }

        public void EmbossDirect() { var s = Capture(); Emboss(Owner(), Translate(s), s.Title); }
        public void InkPrintDirect() { var s = Capture(); InkPrint(s, Translate(s)); }
        public void SaveDirect(string kind) { var s = Capture(); Save(Owner(), Translate(s), kind, s); }

        public override void InkPrint(SourceSnapshot snap, TranslateResult res)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ThaiBrailleStudio");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, SafeName(Path.GetFileNameWithoutExtension(snap.Title)) + " - อักษรเบรลล์.rtf");
            File.WriteAllText(path, BuildInkRtf(snap, res, _settings), Encoding.ASCII);
            _app.Documents.Open(FileName: path, ConfirmConversions: false, AddToRecentFiles: false);
            Status("เปิดตัวอย่างอักษรเบรลล์สำหรับเครื่องพิมพ์ปกติแล้ว กด Ctrl+P เพื่อพิมพ์");
        }

        public void ShowSettings() { ShowSettings(Owner()); }
        public void ShowAbout() { ShowAbout(Owner(), "Thai Braille Studio สำหรับ Microsoft Word"); }

        // ---------------------------------------------------------------- self test (no Word needed)

        public static string SelfTest()
        {
            var log = new StringBuilder();
            Action<bool, string> check = (ok, what) => { if (!ok) throw new Exception("SelfTest failed: " + what); log.AppendLine("ok  " + what); };

            var ribbon = XDocument.Parse(Connect.RibbonXml());
            XNamespace ns = "http://schemas.microsoft.com/office/2009/07/customui";
            var actions = ribbon.Descendants().Select(x => (string)x.Attribute("onAction")).Where(a => a != null).Distinct().ToList();
            foreach (var a in actions) check(typeof(Connect).GetMethod(a, new[] { typeof(object) }) != null, "ribbon callback " + a);
            check(ribbon.Descendants(ns + "tab").Any(), "ribbon tab");

            var s = AddinSettings.FromDictionary(new AddinSettings { Table = "th-g2.ctb", Copies = 3 }.ToDictionary());
            check(s.Table == "th-g2.ctb" && s.Copies == 3 && new AddinSettings().Table == "th-g1.utb", "settings round trip, grade 1 default");
            var combo = AddinSettings.FromDictionary(new AddinSettings { Table = "th-g1-ebae-g2.ctb" }.ToDictionary());
            check(combo.Table == "th-g1-ebae-g2.ctb" && Translations.ThaiTable("g2", "ueb-g1") == "th-g2-ueb-g1.ctb"
                && Translations.ThaiTable("g1", "ueb-g1") == "th-g1.utb" && Translations.Presets.All(Translations.IsKnown)
                && Translations.Describe("lo-g1.utb", "th-g2.ctb").StartsWith("ลาว"), "translation choices: Thai × English, other languages");
            check(TactileLogic.Brf(new[] { "⠁⠃", "⠿" }, 1) == "AB\r\n\f=\r\n"
                && TactileLogic.Marker(@"C:\My Pics\a.png", "แบบ=เส้น", "แผนที่") == "[[ภาพนูน \"C:\\My Pics\\a.png\" แบบ=เส้น แผนที่]]"
                && TactileLogic.Options("Areas", 100, 1, true) == "แบบ=พื้นที่ เข้ม=100 หนา=1 กลับสี", "tactile graphics: BRF, marker, options");
            // flexible layout: A4 holds 32 × 28; a 30-cell text left/right, a top margin moved up gives the room to the bottom
            var a4 = Embossers.FilePapers.First(x => x.Id == "a4");
            var fl = PageFit.Compute(a4, 30, 0, "Left", "Paper", 0, 0);
            var fr = PageFit.Compute(a4, 30, 0, "Right", "Paper", 0, 0);
            var ft = PageFit.Compute(a4, 0, 26, "Paper", "Custom", 0, 0);
            var fbig = PageFit.Compute(a4, 99, 0, "Paper", "Paper", 0, 0);
            check(fl.Left == 0 && fl.Right == 2 && fr.Left == 2 && fr.Right == 0 && ft.Top == 0 && ft.Bottom == 2
                && fbig.Cells == 32 && fbig.Clamped && new AddinSettings().Fit().Left == a4.Left, "flexible page layout (other margin takes the rest)");
            var book = new BookSettings { Cover = true, Contents = true, VolumePages = 60, Title = "นิทาน\nบรรทัดสอง", Producer = "มูลนิธิ" };
            var book2 = BookSettings.Parse(book.Serialize());
            check(book2.Cover && book2.Contents && book2.VolumePages == 60 && book2.Title == book.Title && book2.Producer == "มูลนิธิ"
                && (bool)book2.ToJson()["cover"], "book settings round trip");
            var ws = WordStyles.Build("บท\nข้อความ\nข้อ 1\nอ้าง", new[]
            {
                new WordStyles.Para { Start = 0, Outline = 1 }, new WordStyles.Para { Start = 3, Outline = 10 },
                new WordStyles.Para { Start = 11, Outline = 10, ListType = 2, ListLevel = 1 }, new WordStyles.Para { Start = 17, Outline = 10, Quote = true },
            });
            check(ws != null && string.Join(",", ws) == "Heading1,Body,List1,Block"
                && WordStyles.Build("a\nb", new[] { new WordStyles.Para { Start = 0, Outline = 10 } }) == null, "Word styles per line");
            var vp = Embossers.Find("viewplus-columbia");
            var dots = DriverPrinter.BrailleDots(new[] { "⠁⠃" }, 10, 20);
            check(vp.ThroughDriver && !vp.SendsLayout && Embossers.Find("braillo-400-sr").Protocol == "panel"
                && Embossers.All.Select(m => m.Id).Distinct().Count() == Embossers.All.Length
                && dots.Count == 3 && Math.Abs(dots[1].X - 16.2f) < 0.01 && Math.Abs(dots[2].Y - 22.5f) < 0.01, "embossers: Braillo, ViewPlus driver dots");
            check(BrailleEditorForm.ToBrf(new[] { "⠁⠃⠀", BrailleEditorForm.PageBreak, "⠿" }) == "AB\r\n\f=\r\n"
                && BrailleEditorForm.FromBrf("ab=") == "⠁⠃⠿", "braille editor: BRF in and out, page breaks");

            // phase 3: page ranges, batch list, backups, update stamps
            check(string.Join(",", PageRange.Parse("3, 7-8", 10)) == "2,6,7" && PageRange.Parse("9-", 10).Count == 2
                && BrfPages.Select("A\r\n\fB\r\n\fC\r\n\f", new[] { 2 }) == "C\r\n\f", "page ranges and BRF pages (resume, reprint)");
            var tmpDir = Path.Combine(Path.GetTempPath(), "tbs-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                var bk = Path.Combine(tmpDir, "a" + Backup.Extension);
                Backup.Write(bk, new AddinSettings { Table = "th-g2.ctb", TeamFolder = tmpDir }.ToDictionary(), "[]", "selftest");
                var back = AddinSettings.FromDictionary(Backup.Merge(new AddinSettings().ToDictionary(), Backup.Read(bk).Settings));
                check(back.Table == "th-g2.ctb" && back.TeamFolder == tmpDir, "backup and restore of settings (.tbsbackup)");
                var newer = Updates.IsNewer(BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"a\",\"built\":\"2026-01-01T00:00:00Z\"}"),
                    BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"b\",\"built\":\"2026-02-01T00:00:00Z\"}"));
                check(newer, "update check: a refreshed release is newer");
                log.AppendLine("installed " + (InstalledStamp()?.Describe() ?? "(no version.json)") + ", manual " + (ManualPath() ?? "(online)"));
                File.WriteAllText(Path.Combine(tmpDir, "team-rules.json"),
                    "[{\"Kind\":\"Braille\",\"Source\":\"กขค\",\"Result\":\"⠿⠿\",\"Table\":\"*\",\"Scope\":\"Organization\",\"Status\":\"Active\"}]", new UTF8Encoding(false));
                var exe0 = FindServer(SettingsStore.Load());
                using (var c = new BrailleCoreClient(BrailleCoreClient.DefaultPipeName + ".selftest-team", exe0, 4000))
                {
                    var p = new AddinSettings { TeamFolder = tmpDir }.ToProfile();
                    var tr = c.Translate("กขค", p, null, new[] { "unicode" }, "team");
                    check(tr.Pages.SelectMany(pg => pg.Lines).Any(l => (l.Cells ?? "").Contains("⠿⠿")) && Convert.ToInt32(c.TeamStatus(tmpDir)["approved"]) == 1,
                        "team corrections from a shared folder");
                    try { c.Call("shutdown"); } catch { }
                }
            }
            finally { try { Directory.Delete(tmpDir, true); } catch { } }

            var src = WordText.Normalize("อักษรเบรลล์\rภาษาไทย\a");
            check(src.Length == "อักษรเบรลล์\rภาษาไทย\a".Length, "Word text keeps offsets");

            var exe = FindServer(SettingsStore.Load());
            log.AppendLine("server " + exe);
            using (var c = new BrailleCoreClient(BrailleCoreClient.DefaultPipeName + ".selftest", exe, 4000))
            {
                var res = c.Translate(src, new AddinSettings().ToProfile(), null, new[] { "brf", "pef", "unicode" }, "selftest");
                check(res.PageCount >= 1 && !string.IsNullOrEmpty(res.Brf), "translate through tbs serve");
                var fit = new AddinSettings().Fit();
                check(res.Pages.All(pg => pg.Lines.Count == fit.Lines) && res.Pages[0].Lines[0].Cells.StartsWith("⠼")
                    && BrfPages.AddMargins(res.Brf, fit.Top, fit.Left).StartsWith(string.Concat(Enumerable.Repeat("\r\n", fit.Top)) + new string(' ', fit.Left) + "#"),
                    "as you see: pages at the top left, full; margins added when embossing");
                var snap = new SourceSnapshot { Text = src, Title = "selftest.docx" };
                var rtf = BuildInkRtf(snap, res, new AddinSettings());
                check(rtf.StartsWith("{\\rtf1") && rtf.Contains("\\u10"), "ink print RTF");
                try { c.Call("shutdown"); } catch { }
            }
            return log.ToString();
        }
    }
}
