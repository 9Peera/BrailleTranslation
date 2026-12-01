using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin.Logic;
using ThaiBraille.WordAddin.UI;

namespace ThaiBraille.WordAddin
{
    /// <summary>The text that was sent for translation and where it came from (a Word range, a file, a Notepad++ tab).</summary>
    public sealed class SourceSnapshot
    {
        public object Document;          // Word Document (late-bound) or null
        public string FilePath = "";     // file the text came from, if any (document corrections are kept beside it)
        public int BaseStart;
        public string Text = "";
        public string Title = "";
        public string Folder = "";
        public bool WholeDocument;
        public bool Markdown;            // imported documents: "# " headings are centred
        public List<string> Styles;      // Word: paragraph style per line (heading/list/quote), or null
        public List<Dictionary<string, object>> Tables;   // Word tables (cell offsets in Text)
        public List<Dictionary<string, object>> Notes;    // Word footnotes and endnotes {at, text}
        public List<Dictionary<string, object>> Graphics; // Word pictures {at, path?, options?, caption?}
    }

    public sealed class Win32Window : IWin32Window
    {
        public Win32Window(IntPtr h) { Handle = h; }
        public IntPtr Handle { get; private set; }
    }

    /// <summary>
    /// Everything that is the same in Word, Notepad++ and the standalone app: the translator service, corrections,
    /// embossing, saving, settings. Hosts supply where document corrections live, the owner window and ink print.
    /// </summary>
    public abstract partial class BrailleHost : IDisposable
    {
        public const string Caption = "Thai Braille Studio";

        private BrailleCoreClient _client;
        protected AddinSettings _settings;
        private readonly List<Dictionary<string, object>> _onceRules = new List<Dictionary<string, object>>();

        protected BrailleHost() { _settings = SettingsStore.Load(); InstallHelpKey(); }

        public AddinSettings Settings { get { return _settings; } }

        public abstract IWin32Window Owner();
        protected virtual void Status(string text) { }
        public abstract List<Dictionary<string, object>> LoadDocRules(SourceSnapshot snap);
        public abstract void SaveDocRules(SourceSnapshot snap, List<Dictionary<string, object>> rules);
        public abstract void InkPrint(SourceSnapshot snap, TranslateResult res);

        // ---------------------------------------------------------------- service

        public static string FindServer(AddinSettings s)
        {
            var dir = Path.GetDirectoryName(typeof(BrailleHost).Assembly.Location) ?? "";
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var candidates = new[]
            {
                s == null ? "" : s.ServerPath,
                Path.Combine(dir, "..", "core", "tbs.exe"),
                Path.Combine(dir, "core", "tbs.exe"),
                Path.Combine(dir, "tbs.exe"),
                Path.Combine(local, "ThaiBrailleStudio", "core", "tbs.exe"),
                Path.Combine(pf, "ThaiBrailleStudio", "core", "tbs.exe"),
                Path.Combine(roaming, "nvda", "addons", "thaiBrailleStudio", "core", "tbs.exe"),
            };
            foreach (var c in candidates)
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return Path.GetFullPath(c);
            throw new FileNotFoundException("ไม่พบตัวแปลอักษรเบรลล์ (tbs.exe) — ติดตั้งใหม่ หรือระบุตำแหน่งในหน้าตั้งค่า");
        }

        protected BrailleCoreClient Client
        {
            get
            {
                if (_client == null) _client = new BrailleCoreClient(null, FindServer(_settings), 4000);
                return _client;
            }
        }

        protected T WithService<T>(Func<BrailleCoreClient, T> f)
        {
            try { return f(Client); }
            catch (IOException)
            {
                // The service was closed (for example by NVDA or a restart); reconnect once.
                if (_client != null) _client.Dispose();
                _client = null;
                return f(Client);
            }
        }

        // ---------------------------------------------------------------- translate and correct

        public TranslateResult Translate(SourceSnapshot snap)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            Status("กำลังแปลอักษรเบรลล์...");
            try
            {
                List<Dictionary<string, object>> rules = LoadDocRules(snap);
                // Layout corrections are kept with the document corrections but go to the formatter, not the rules.
                var layout = rules.Where(IsLayout).ToList();
                rules.RemoveAll(IsLayout);
                rules.AddRange(_onceRules);
                var profile = _settings.ToProfile();
                profile.Markdown = snap.Markdown;
                profile.FormatOverrides = layout.Select(r => new KeyValuePair<string, string>((string)r["Source"], (string)r["Layout"])).ToList();
                if (string.IsNullOrWhiteSpace(profile.RunningHead) && _settings.RunningHeadFromTitle)
                {
                    var title = DocumentTitle(snap);
                    if (!string.IsNullOrWhiteSpace(title)) profile.RunningHead = title.Trim();
                }
                var book = LoadBook(snap);
                if (book.Enabled)
                {
                    if (string.IsNullOrWhiteSpace(book.Title)) book.Title = DocumentTitle(snap) ?? "";
                    profile.Book = book.ToJson();
                }
                return WithService(c => c.Translate(snap.Text, profile, rules, new[] { "brf", "pef", "unicode" }, snap.Title, snap.Styles, snap.Tables, snap.Notes, snap.Graphics));
            }
            finally { Cursor.Current = old; Status(""); }
        }

        private static bool IsLayout(Dictionary<string, object> r) { object k; return r.TryGetValue("Kind", out k) && (k as string) == "Layout"; }

        /// <summary>The document's own title (Word: File → Info → Title), for the running head.</summary>
        public virtual string DocumentTitle(SourceSnapshot snap) { return null; }

        /// <summary>Layout corrections of this document: paragraph key → kind.</summary>
        public List<KeyValuePair<string, string>> LayoutCorrections(SourceSnapshot snap)
        {
            return LoadDocRules(snap).Where(IsLayout).Select(r => new KeyValuePair<string, string>((string)r["Source"], (string)r["Layout"])).ToList();
        }

        /// <summary>
        /// Corrects the automatic layout for the paragraph starting with <paramref name="key"/> (kept with the document):
        /// body, block, heading1-3, list, break, join; "auto" removes the correction.
        /// </summary>
        public void SetLayout(SourceSnapshot snap, string key, string kind)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0) return;
            var list = LoadDocRules(snap);
            list.RemoveAll(r => IsLayout(r) && (string)r["Source"] == key);
            if (kind != "auto") list.Add(new Dictionary<string, object> { { "Kind", "Layout" }, { "Source", key }, { "Layout", kind } });
            SaveDocRules(snap, list);
        }

        /// <summary>Shows the correction dialog and stores the rule. Returns true when a rule was saved.</summary>
        public bool Correct(IWin32Window owner, SourceSnapshot snap, string word)
        {
            using (var f = new CorrectionForm(word, _settings.Table))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                Apply(snap, f.Word, f.IsBraille, f.Value, f.Scope);
                return true;
            }
        }

        public void Apply(SourceSnapshot snap, string word, bool braille, string value, string scope)
        {
            word = WordText.ValidateWord(word);
            string dots = braille ? WordText.NormalizeDots(value) : null;
            string result = braille ? WordText.DotsToCells(dots) : value.Trim();
            if (!braille && result.Length == 0) throw new ArgumentException("ยังไม่ได้พิมพ์คำที่ถูกต้อง");
            switch (scope)
            {
                case "Once":
                    _onceRules.RemoveAll(r => Same(r, word, braille));
                    _onceRules.Add(Rule(word, braille, result, "Once"));
                    break;
                case "Document":
                    List<Dictionary<string, object>> list = LoadDocRules(snap);
                    list.RemoveAll(r => Same(r, word, braille));
                    list.Add(Rule(word, braille, result, "Document"));
                    SaveDocRules(snap, list);
                    break;
                default:
                    var added = WithService(c => braille
                        ? c.AddBrailleCorrection(word, dots, _settings.Table, scope)
                        : c.AddTextCorrection(word, result, scope));
                    // "ทั้งองค์กร" with a team folder: sent to the team for approval too
                    object id;
                    if (scope == "Organization" && !string.IsNullOrWhiteSpace(_settings.TeamFolder) && added != null && added.TryGetValue("Id", out id))
                        try { WithService(c => c.TeamPropose(_settings.TeamFolder, Environment.UserName, new[] { Convert.ToInt64(id) })); }
                        catch (Exception ex) { Status("ส่งคำแก้ให้ทีมไม่ได้: " + ex.Message); }
                    break;
            }
        }

        private Dictionary<string, object> Rule(string word, bool braille, string result, string scope)
        {
            return new Dictionary<string, object>
            {
                { "Kind", braille ? "Braille" : "Text" }, { "Source", word }, { "Result", result },
                { "Table", braille ? _settings.Table : "*" }, { "Scope", scope }, { "Status", "Active" },
            };
        }

        private bool Same(Dictionary<string, object> r, string word, bool braille)
        {
            return (string)r["Source"] == word && (string)r["Kind"] == (braille ? "Braille" : "Text")
                && (!braille || (string)r["Table"] == _settings.Table);
        }

        /// <summary>Imports a PDF, EPUB, DAISY, DOCX, HTML or image (OCR as set in the settings) through the service.</summary>
        public ImportResult Import(string path)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            Status("กำลังนำเข้า " + Path.GetFileName(path) + "...");
            try
            {
                var ocr = OcrSettings();
                return WithService(c => c.Import(path, ocr));
            }
            finally { Cursor.Current = old; Status(""); }
        }

        // ---------------------------------------------------------------- book (หนังสือ)

        /// <summary>The book settings of a document: Word keeps them inside the document; elsewhere they are in the
        /// settings. Producer, transcriber and proofreader always come from the settings when the document has none.</summary>
        public virtual BookSettings LoadBook(SourceSnapshot snap)
        {
            var b = (_settings.Book ?? new BookSettings()).Clone();
            return b;
        }

        public virtual void SaveBook(SourceSnapshot snap, BookSettings book)
        {
            _settings.Book = book.Clone();
            SettingsStore.Save(_settings);
        }

        /// <summary>Remembers who produces the books (the same from book to book).</summary>
        protected void RememberMakers(BookSettings book)
        {
            if (_settings.Book == null) _settings.Book = new BookSettings();
            _settings.Book.Producer = book.Producer; _settings.Book.Transcriber = book.Transcriber; _settings.Book.Proofreader = book.Proofreader;
            SettingsStore.Save(_settings);
        }

        /// <summary>หนังสือ: cover, contents, volumes, who produced it. Returns true when saved.</summary>
        public bool ShowBook(IWin32Window owner, SourceSnapshot snap)
        {
            var book = LoadBook(snap);
            if (string.IsNullOrWhiteSpace(book.Producer) && _settings.Book != null) book.Producer = _settings.Book.Producer;
            if (string.IsNullOrWhiteSpace(book.Transcriber) && _settings.Book != null) book.Transcriber = _settings.Book.Transcriber;
            if (string.IsNullOrWhiteSpace(book.Proofreader) && _settings.Book != null) book.Proofreader = _settings.Book.Proofreader;
            if (string.IsNullOrWhiteSpace(book.Year)) book.Year = BookSettings.ThaiYear();
            using (var f = new BookForm(book, snap == null ? "" : DocumentTitle(snap)))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                SaveBook(snap, f.Book);
                RememberMakers(f.Book);
                return true;
            }
        }

        /// <summary>A BRF / PEF / Unicode braille file read back as print, with the table in the settings.</summary>
        public string BackTranslate(string path)
        {
            return BackTranslateDetailed(path).Text;
        }

        public BackResult BackTranslateDetailed(string path)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try { return WithService(c => c.BackTranslateDetailed(path, null, _settings.Table)); }
            finally { Cursor.Current = old; }
        }

        /// <summary>
        /// Words that read both as Thai and as English: the person chooses (and the choices are remembered for the
        /// next file). Returns the text with the choices applied.
        /// </summary>
        public string CheckBackReading(IWin32Window owner, BackResult res)
        {
            if (res.Reviews.Count == 0) return res.Text;
            using (var f = new BackReviewForm(res))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return res.Text;
                var flips = f.Flipped;
                if (f.Remember)
                    foreach (var r in flips)
                        try { WithService(c => { c.AddBackRule(r.Cells, r.Alternative, _settings.Table); return 0; }); } catch { }
                return BackReviewForm.Apply(res, flips);
            }
        }

        private OcrOptions OcrSettings()
        {
            return new OcrOptions
            {
                Engine = _settings.OcrEngine, Url = _settings.OcrUrl, Model = _settings.OcrModel,
                ApiKey = SettingsStore.LoadOcrKey(), Tesseract = _settings.TesseractPath,
            };
        }

        /// <summary>Daily, in the background, on its own connection: the update runs in the translator service and
        /// finishes there even if this program closes first.</summary>
        public void UpdateOcrInBackground()
        {
            if (!_settings.AutoUpdateOcr) return;
            var ocr = OcrSettings();
            string exe;
            try { exe = FindServer(_settings); } catch { return; }
            var t = new System.Threading.Thread(() =>
            {
                try { using (var c = new BrailleCoreClient(null, exe, 4000)) c.UpdateOcr(ocr, true); } catch { }
            }) { IsBackground = true, Name = "OCR update" };
            t.Start();
        }

        /// <summary>Checks a Typhoon connection with the values in the settings dialog (key null = the saved one).</summary>
        public string TestOcr(string url, string key, string model)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try { var r = WithService(c => c.TestOcr(url, key, model)); return (r.Key ? "✓ " : "✗ ") + r.Value; }
            finally { Cursor.Current = old; }
        }

        /// <summary>The braille of a short sample with a table (settings: shows what the chosen grades look like).</summary>
        public string SampleBraille(string table, string text)
        {
            var p = new ThaiBraille.Client.BrailleProfileOptions
            {
                Table = table, ThaiTable = _settings.ThaiTable, Width = 120, Lines = 25, Indent = 0, PageNumbers = "None", Format = "Original",
            };
            var r = WithService(c => c.Translate(text, p));
            return string.Join(" ", r.Pages.SelectMany(pg => pg.Lines).Select(l => l.Cells.Trim('\u2800', ' ')).Where(x => x.Length > 0));
        }

        /// <summary>Runs the OCR update now and describes the result.</summary>
        public string UpdateOcrNow()
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                var r = WithService(c => c.UpdateOcr(OcrSettings(), false));
                var sb = new StringBuilder();
                foreach (var key in new[] { "updated", "current", "notices", "errors" })
                {
                    object list;
                    if (!r.TryGetValue(key, out list) || !(list is List<object> items) || items.Count == 0) continue;
                    sb.AppendLine(key == "updated" ? "อัปเดตแล้ว:" : key == "current" ? "เป็นรุ่นล่าสุดอยู่แล้ว:" : key == "notices" ? "แจ้งให้ทราบ:" : "ตรวจไม่สำเร็จ:");
                    foreach (var x in items) sb.AppendLine("  • " + x);
                }
                return sb.Length == 0 ? "ไม่มีอะไรต้องอัปเดต" : sb.ToString();
            }
            finally { Cursor.Current = old; }
        }

        // ---------------------------------------------------------------- output

        public void Emboss(IWin32Window owner, TranslateResult res, string title)
        {
            if (string.IsNullOrWhiteSpace(_settings.Embosser))
            {
                MessageBox.Show(owner, "ยังไม่ได้เลือกเครื่องพิมพ์อักษรเบรลล์ — เลือกได้ในหน้าตั้งค่า", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowSettings(owner);
                if (string.IsNullOrWhiteSpace(_settings.Embosser)) return;
            }
            var model = _settings.Model;
            int cells = _settings.EffectiveCells, lines = _settings.EffectiveLines;
            if (cells <= 0 || lines <= 0) { var size = MeasuredLayout(res); if (cells <= 0) cells = size.Item1; if (lines <= 0) lines = size.Item2; }
            bool booklet = _settings.Booklet;
            var checks = res.Checks;
            if (model.ThroughDriver) { EmbossThroughDriver(owner, res, title, model, checks); return; }
            var msg = string.Format("ส่งอักษรเบรลล์ {0} หน้า ({1} ตัวอักษร × {2} บรรทัด{3}) ไปยัง \"{4}\" ({5}) จำนวน {6} ชุด?",
                res.PageCount, cells, lines, booklet ? ", บุ๊กเล็ต" : _settings.Duplex && model.Duplex ? ", พิมพ์สองหน้า" : "", _settings.Embosser, model.Name, _settings.Copies);
            if (booklet) msg += "\n\nบุ๊กเล็ต: ตั้งชนิดการพิมพ์ (Print type) ที่แผงควบคุมของเครื่องเป็น booklet ก่อน แล้วใส่กระดาษแผ่นแนวนอน";
            if (!model.SendsLayout && model.Id != "generic") msg += "\n\nรุ่นนี้ต้องตั้งขนาดหน้าที่แผงควบคุมของเครื่องให้ตรงกันก่อน";
            if (model.Protocol == "panel") msg += "\n\nตั้งขนาดหน้าที่แผงควบคุมของเครื่องให้ตรงกับ " + cells + " ตัวอักษร × " + lines + " บรรทัด";
            if (res.Volumes.Count > 1) msg += "\n\n" + string.Join("\n", res.Volumes.Select(v => string.Format("เล่ม {0}: {1} หน้า", v.Number, v.Pages)));
            if (checks.Count > 0) msg += string.Format("\n\nตรวจก่อนพิมพ์ {0} เรื่อง (F8 ในหน้าแสดงตัวอย่าง): {1}", checks.Count,
                string.Join("; ", checks.Take(3).Select(c => c.Text)) + (checks.Count > 3 ? " …" : ""));
            int words = res.Review.Count - checks.Count;
            if (words > 0) msg += string.Format("\n\nมี {0} คำที่ควรตรวจก่อนพิมพ์", words);
            if (res.HardSplits > 0) msg += string.Format("\nมีการตัดกลางคำ {0} ครั้ง", res.HardSplits);
            msg += "\n\n" + _settings.DescribeLayout();
            string range = null;
            var chosen = EmbossForm.Ask(owner, msg, res.Pages.Count, PageLabels(res), ref range);
            if (chosen == null) return;
            var brf = chosen.Count == res.Pages.Count ? res.Brf ?? "" : BrfPages.Select(res.Brf ?? "", chosen);
            brf = WithPageMargins(brf, _settings.MarginsAtPrint);   // as you see: the page margins come now
            var job = Embossers.Job(model, brf, cells, lines, _settings.Duplex, _settings.Copies, booklet);
            for (int i = 0; i < job.Sends; i++) RawPrinter.Send(_settings.Embosser, title + " (อักษรเบรลล์)", job.Data);
            MessageBox.Show(owner, "ส่งงานพิมพ์อักษรเบรลล์แล้ว: " + PageRange.Describe(chosen, res.Pages.Count, PageLabels(res)), Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>A BRF "as you see" with the page margins of the settings added (when <paramref name="add"/>).</summary>
        public string WithPageMargins(string brf, bool add)
        {
            if (!add) return brf;
            var f = _settings.Fit();
            return BrfPages.AddMargins(brf, f.Top, f.Left);
        }

        /// <summary>Where the first cell goes on the sheet for driver embossers: the paper's braille area centred on the
        /// sheet, moved by the page margins when they are not in the pages already.</summary>
        private void DriverOrigin(bool addMargins, out float left, out float top)
        {
            var paper = _settings.SelectedPaper;
            left = (float)Math.Max(0, (paper.WidthMm - paper.Cells * DriverPrinter.CellMm) / 2 + 1);
            top = (float)Math.Max(0, (paper.HeightMm - paper.Lines * DriverPrinter.LineMm) / 2 + 1);
            if (!addMargins) return;
            var f = _settings.Fit();
            left += f.Left * DriverPrinter.CellMm;
            top += f.Top * DriverPrinter.LineMm;
        }

        /// <summary>The number printed on each braille page (ก2 for preliminary pages), for choosing pages to emboss.</summary>
        public static List<string> PageLabels(TranslateResult res)
        {
            return res.Pages.Select(p => !string.IsNullOrEmpty(p.Label) ? p.Label : p.Prelim ? "" : p.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        }

        /// <summary>ViewPlus and other driver embossers: each page drawn as dots at braille spacing, through Windows printing.</summary>
        private void EmbossThroughDriver(IWin32Window owner, TranslateResult res, string title, EmbosserModel model, List<ReviewItem> checks)
        {
            float left, top;
            DriverOrigin(_settings.MarginsAtPrint, out left, out top);
            var pages = res.Pages.Select(p => DriverPrinter.BrailleDots(p.Lines.Select(l => l.Cells).ToList(), left, top)).ToList();
            var msg = string.Format("พิมพ์อักษรเบรลล์ {0} หน้า ผ่านไดรเวอร์ของ \"{1}\" ({2}) จำนวน {3} ชุด?\n\n" +
                "ในไดรเวอร์ (Printing Preferences) ให้เลือกกระดาษ {4} และการพิมพ์สองหน้าตามต้องการ " +
                "อักษรเบรลล์ถูกวาดเป็นจุดตามระยะมาตรฐาน (จุดห่าง 2.5 มม. ช่องห่าง 6.2 มม. บรรทัดห่าง 10 มม.)",
                res.PageCount, _settings.Embosser, model.Name, _settings.Copies, _settings.SelectedPaper.Name);
            msg += "\n\n" + _settings.DescribeLayout();
            if (checks.Count > 0) msg += string.Format("\n\nตรวจก่อนพิมพ์ {0} เรื่อง (F8 ในหน้าแสดงตัวอย่าง)", checks.Count);
            string range = null;
            var chosen = EmbossForm.Ask(owner, msg, res.Pages.Count, PageLabels(res), ref range);
            if (chosen == null) return;
            DriverPrinter.Print(_settings.Embosser, title + " (อักษรเบรลล์)", chosen.Select(i => pages[i]).ToList(), _settings.Copies);
            MessageBox.Show(owner, "ส่งงานพิมพ์อักษรเบรลล์ผ่านไดรเวอร์แล้ว", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------------------------------------------------------------- tactile graphics (ภาพนูน)

        public GraphicResult GraphicCells(Dictionary<string, object> options) { return WithService(c => c.GraphicCells(options)); }

        public GraphicResult GraphicPage(Dictionary<string, object> options) { return WithService(c => c.GraphicPage(options)); }

        /// <summary>A short text (a picture's title) as braille lines of at most <paramref name="width"/> cells.</summary>
        public List<string> BrailleLines(string text, int width)
        {
            var p = _settings.ToProfile();
            p.Width = Math.Max(4, width); p.Lines = 200; p.Indent = 0; p.PageNumbers = "None"; p.PrintPages = "None"; p.Format = "Original";
            p.Paper = null; p.MarginTop = p.MarginBottom = p.MarginLeft = p.MarginRight = 0; p.RunningHead = null; p.MarginsAtPrint = false;
            var r = WithService(c => c.Translate(text, p));
            return r.Pages.SelectMany(pg => pg.Lines).Select(l => (l.Cells ?? "").TrimEnd('\u2800')).Where(l => l.Length > 0).ToList();
        }

        /// <summary>One line of braille cells read back as print (the braille editor's "ตัวพิมพ์" line).</summary>
        public string BackTranslateCells(string cells)
        {
            return WithService(c => c.BackTranslate(null, cells, _settings.Table));
        }

        /// <summary>The braille editor, with a file or with lines (from the preview).</summary>
        public void ShowEditor(IWin32Window owner, string path = null, IEnumerable<string> lines = null, string title = null)
        {
            using (var f = new BrailleEditorForm(this, path, lines, title)) f.ShowDialog(owner);
        }

        /// <summary>Sends a BRF (a braille-cell graphic) to the braille embosser chosen in the settings.</summary>
        /// <param name="margins">Ask whether to add the page margins, checked as given (null: never add them — a tactile
        /// page already fills the paper).</param>
        public void EmbossBrf(IWin32Window owner, string brf, string title, bool? margins = null)
        {
            if (string.IsNullOrWhiteSpace(_settings.Embosser))
            {
                MessageBox.Show(owner, "ยังไม่ได้เลือกเครื่องพิมพ์อักษรเบรลล์ — เลือกได้ในหน้าตั้งค่า", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowSettings(owner);
                if (string.IsNullOrWhiteSpace(_settings.Embosser)) return;
            }
            var model = _settings.Model;
            int cells = Math.Max(4, _settings.EffectiveCells), lines = Math.Max(3, _settings.EffectiveLines);
            if (model.ThroughDriver)
            {
                string r1 = null; bool m1;
                int count1 = BrfPages.Split(brf).Count;
                var c1 = EmbossForm.Ask(owner, string.Format("พิมพ์ \"{0}\" {1} หน้า ผ่านไดรเวอร์ของ \"{2}\"\n\n{3}", title, count1, _settings.Embosser, _settings.DescribeLayout()),
                    count1, null, ref r1, margins, out m1);
                if (c1 == null) return;
                float left, top;
                DriverOrigin(m1, out left, out top);
                var pagesDots = BrfPages.Split(brf).Select(pg => DriverPrinter.BrailleDots(pg.Replace("\r", "").Split('\n')
                    .Select(BrailleEditorForm.FromBrf).ToList(), left, top)).ToList();
                DriverPrinter.Print(_settings.Embosser, title, c1.Select(i => pagesDots[i]).ToList());
                return;
            }
            int pages = BrfPages.Split(brf).Count;
            string r2 = null; bool m2;
            var c2 = EmbossForm.Ask(owner, string.Format("ส่ง \"{0}\" {1} หน้า ไปยัง \"{2}\"\n\n{3}", title, pages, _settings.Embosser, _settings.DescribeLayout()),
                pages, null, ref r2, margins, out m2);
            if (c2 == null) return;
            var job = Embossers.Job(model, WithPageMargins(c2.Count == pages ? brf : BrfPages.Select(brf, c2), m2), cells, lines, _settings.Duplex, 1, false);
            for (int i = 0; i < job.Sends; i++) RawPrinter.Send(_settings.Embosser, title + " (ภาพนูน)", job.Data);
        }

        /// <summary>Opens the tactile graphics tool; <paramref name="insert"/> (Word, Notepad++) puts a [[ภาพนูน …]] marker in the document.</summary>
        public void ShowTactile(IWin32Window owner, Action<string> insert)
        {
            using (var f = new TactileForm(this, insert)) f.ShowDialog(owner);
        }

        /// <summary>Widest line and longest page of a result (when the layout came from the paper size).</summary>
        public static Tuple<int, int> MeasuredLayout(TranslateResult res)
        {
            int cells = 0, lines = 0;
            foreach (var p in res.Pages)
            {
                lines = Math.Max(lines, p.Lines.Count);
                foreach (var l in p.Lines) cells = Math.Max(cells, (l.Cells ?? "").Length);
            }
            return Tuple.Create(cells, lines);
        }

        public static string BuildInkRtf(SourceSnapshot snap, TranslateResult res, AddinSettings s)
        {
            var pages = res.Pages.Select(p => (IList<InkLine>)p.Lines.Select(l => new InkLine
            {
                Cells = l.Cells, IsPageNumber = l.IsPageNumber,
                Text = WordText.LineSource(snap.Text, l.Spans.Select(x => (x.Start, x.Length))),
            }).ToList()).ToList();
            var size = AddinSettings.PaperSize(s.Paper);
            return InkRtf.Build(pages, size.W, size.H, s.Interline, title: snap.Title);
        }

        public void Save(IWin32Window owner, TranslateResult res, string kind, SourceSnapshot snap)
        {
            string filter, ext;
            switch (kind)
            {
                case "pef": filter = "Portable Embosser Format (*.pef)|*.pef"; ext = ".pef"; break;
                case "txt": filter = "ข้อความอักษรเบรลล์ Unicode (*.txt)|*.txt"; ext = ".txt"; break;
                default: filter = "Braille Ready File (*.brf)|*.brf"; ext = ".brf"; break;
            }
            using (var d = new SaveFileDialog { Filter = filter, DefaultExt = ext, AddExtension = true, OverwritePrompt = true,
                FileName = SafeName(Path.GetFileNameWithoutExtension(snap.Title)) + ext })
            {
                if (!string.IsNullOrEmpty(snap.Folder) && Directory.Exists(snap.Folder)) d.InitialDirectory = snap.Folder;
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                switch (kind)
                {
                    case "pef": File.WriteAllText(d.FileName, res.Pef ?? "", new UTF8Encoding(false)); break;
                    case "txt": File.WriteAllText(d.FileName, res.Unicode ?? "", new UTF8Encoding(true)); break;
                    default:
                        File.WriteAllText(d.FileName, res.Brf ?? "", Encoding.ASCII);
                        // the print text beside the BRF: reading the file back gives English words and names exactly
                        if (!string.IsNullOrEmpty(res.Source)) File.WriteAllText(d.FileName + ".tbs", res.Source, new UTF8Encoding(false));
                        // a book in volumes: one BRF per volume too (ชื่อ เล่ม 1.brf …)
                        if (res.Volumes.Count > 1)
                            foreach (var v in res.Volumes.Where(v => v.Brf != null))
                                File.WriteAllText(Path.Combine(Path.GetDirectoryName(d.FileName), Path.GetFileNameWithoutExtension(d.FileName) + " เล่ม " + v.Number + ".brf"), v.Brf, Encoding.ASCII);
                        break;
                }
            }
        }

        public static string SafeName(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "เอกสาร" : s;
        }

        // ---------------------------------------------------------------- settings, about, errors

        public void ShowSettings(IWin32Window owner)
        {
            using (var f = new SettingsForm(_settings, UpdateOcrNow, TestOcr, sample: SampleBraille))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return;
                var old = _settings.ServerPath;
                _settings = f.Result;
                SettingsStore.Save(_settings);
                if (old != _settings.ServerPath && _client != null) { _client.Dispose(); _client = null; }
            }
        }

        /// <summary>Quick switch (ribbon menu, Studio key): use one of <see cref="Translations.Presets"/> and say so.</summary>
        public string UseTranslation(string table)
        {
            if (!Translations.IsKnown(table)) throw new ArgumentException("ไม่รู้จักการแปล " + table);
            _settings.Table = table;
            SettingsStore.Save(_settings);
            var msg = "การแปล: " + Translations.Describe(table, _settings.ThaiTable);
            Status(msg);
            return msg;
        }

        public void ShowAbout(IWin32Window owner, string product)
        {
            var v = typeof(BrailleHost).Assembly.GetName().Version;
            var sb = new StringBuilder();
            sb.AppendLine(product);
            sb.AppendLine("รุ่น " + v);
            sb.AppendLine("แปลอักษรเบรลล์ไทยด้วยตาราง liblouis (เกรด 0, 1, 2)");
            try
            {
                var info = WithService(c => c.Info());
                object lv; if (info.TryGetValue("liblouis", out lv)) sb.AppendLine("liblouis " + lv);
                sb.AppendLine("ตัวแปล: " + FindServer(_settings));
            }
            catch (Exception ex) { sb.AppendLine("ตัวแปล: " + ex.Message); }
            sb.AppendLine();
            sb.AppendLine("สัญญาอนุญาต GPL-2.0 — https://github.com/9Peera/BrailleTranslation");
            MessageBox.Show(owner, sb.ToString(), Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public void ShowError(Exception ex)
        {
            var e = ex.GetBaseException();
            bool expected = e is BrailleCoreException || e is InvalidOperationException || e is ArgumentException || e is FileNotFoundException;
            var msg = expected ? e.Message : "เกิดข้อผิดพลาด: " + e.Message;
            try { WithService(c => { c.LogError(AppName, e.GetType().Name + ": " + e.Message + " @ " + FirstFrame(e)); return 0; }); } catch { }
            if (expected) { MessageBox.Show(Owner(), msg, Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            // An unexpected error: one key to report it, already described.
            if (MessageBox.Show(Owner(), msg + "\n\nส่งรายงานปัญหานี้ให้ผู้พัฒนาไหม? (ข้อมูลกรอกไว้ให้แล้ว)", Caption,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                try { ReportProblem(Owner(), "เกิดข้อผิดพลาด: " + e.Message + "\r\n", null, null); }
                catch (Exception ex2) { MessageBox.Show(Owner(), ex2.GetBaseException().Message, Caption); }
            }
        }

        private static string FirstFrame(Exception e)
        {
            var st = e.StackTrace ?? "";
            var nl = st.IndexOf('\n');
            return (nl > 0 ? st.Substring(0, nl) : st).Trim();
        }

        /// <summary>Which program the user is in, for problem reports.</summary>
        public virtual string AppName { get { return "Thai Braille Studio"; } }

        /// <summary>
        /// "แจ้งปัญหา": asks what happened, builds the report (versions, settings, the text and braille in question,
        /// recent errors), copies it, saves it as a file and opens a filled-in e-mail (mail program or Gmail) or GitHub issue.
        /// </summary>
        /// <summary>Builds the report through the service (keys: subject, body, file, mailto, gmail, github, to).</summary>
        public Dictionary<string, string> BuildReport(string description, string contact, string text, string braille)
        {
            var settings = _settings.ToDictionary();
            settings.Remove("ReportContact");
            var profile = _settings.ToProfile();
            return WithService(cl => cl.BuildReport(description, contact, AppName, settings, text, braille, profile));
        }

        public void ReportProblem(IWin32Window owner, string description, string text, string braille)
        {
            Func<string, string, bool, Dictionary<string, string>> build = (d, c, attach) =>
                BuildReport(d, c, attach ? text : null, attach ? braille : null);
            using (var f = new UI.ReportForm(description, _settings.ReportContact, !string.IsNullOrEmpty(text), "9peera@gmail.com",
                       (d, c, attach) => build(d, c, attach)["body"]))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return;
                var rep = build(f.Description, f.Contact, f.AttachText);
                if (f.Contact != (_settings.ReportContact ?? "")) { _settings.ReportContact = f.Contact; try { SettingsStore.Save(_settings); } catch { } }
                try { Clipboard.SetText(rep["subject"] + "\r\n\r\n" + rep["body"].Replace("\n", "\r\n")); } catch { }
                string how;
                if (f.Channel == UI.ReportChannel.GitHub) { ReportSender.Open(rep["github"]); how = "เปิดหน้าแจ้งปัญหาบน GitHub แล้ว (ต้องเข้าสู่ระบบ GitHub) ตรวจแล้วกด Submit new issue"; }
                else if (ReportSender.HasMailProgram()) { ReportSender.Open(rep["mailto"]); how = "เปิดโปรแกรมอีเมลพร้อมข้อความถึง " + rep["to"] + " แล้ว ตรวจแล้วกดส่ง"; }
                else { ReportSender.Open(rep["gmail"]); how = "เปิด Gmail ในเบราว์เซอร์พร้อมข้อความถึง " + rep["to"] + " แล้ว ตรวจแล้วกด Ctrl+Enter เพื่อส่ง"; }
                MessageBox.Show(owner, how + "\n\nรายงานฉบับเต็มอยู่ในคลิปบอร์ด (กด Ctrl+V วางได้) และบันทึกไว้ที่\n" + rep["file"] +
                    "\n\nถ้าหน้าอีเมลไม่เปิด ให้ส่งไฟล์นี้ไปที่ " + rep["to"], "แจ้งปัญหาการใช้งาน", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        /// <summary>Stops the translator service (used by self tests and before files are replaced).</summary>
        public void ShutdownService()
        {
            try { WithService(c => c.Call("shutdown")); } catch { }
            if (_client != null) { _client.Dispose(); _client = null; }
        }

        public virtual void Dispose()
        {
            RemoveHelpKey();
            if (_updateTimer != null) { _updateTimer.Stop(); _updateTimer.Dispose(); _updateTimer = null; }
            if (_client != null) { _client.Dispose(); _client = null; }
        }
    }
}
