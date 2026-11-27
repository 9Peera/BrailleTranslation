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
    /// <summary>The text that was sent for translation and where it came from in Word.</summary>
    public sealed class SourceSnapshot
    {
        public dynamic Document;
        public int BaseStart;
        public string Text = "";
        public string Title = "";
        public string Folder = "";
        public bool WholeDocument;
    }

    public sealed class Win32Window : IWin32Window
    {
        public Win32Window(IntPtr h) { Handle = h; }
        public IntPtr Handle { get; private set; }
    }

    /// <summary>Everything the ribbon does. Word's object model is used late-bound (dynamic), so no PIAs are needed.</summary>
    public sealed class AddinController : IDisposable
    {
        public const string DocVariable = "ThaiBrailleStudio.Rules";
        public const string Caption = "Thai Braille Studio";

        private readonly dynamic _app;
        private BrailleCoreClient _client;
        private AddinSettings _settings;
        private readonly List<Dictionary<string, object>> _onceRules = new List<Dictionary<string, object>>();

        public AddinController(object application)
        {
            _app = application;
            _settings = SettingsStore.Load();
        }

        public AddinSettings Settings { get { return _settings; } }

        // ---------------------------------------------------------------- service

        public static string FindServer(AddinSettings s)
        {
            var dir = Path.GetDirectoryName(typeof(AddinController).Assembly.Location) ?? "";
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var candidates = new[]
            {
                s == null ? "" : s.ServerPath,
                Path.Combine(dir, "..", "core", "tbs.exe"),
                Path.Combine(dir, "core", "tbs.exe"),
                Path.Combine(local, "ThaiBrailleStudio", "core", "tbs.exe"),
                Path.Combine(pf, "ThaiBrailleStudio", "core", "tbs.exe"),
                Path.Combine(roaming, "nvda", "addons", "thaiBrailleStudio", "core", "tbs.exe"),
            };
            foreach (var c in candidates)
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return Path.GetFullPath(c);
            throw new FileNotFoundException("ไม่พบตัวแปลอักษรเบรลล์ (tbs.exe) — ติดตั้งใหม่ หรือระบุตำแหน่งในหน้าตั้งค่า");
        }

        private BrailleCoreClient Client
        {
            get
            {
                if (_client == null) _client = new BrailleCoreClient(null, FindServer(_settings), 4000);
                return _client;
            }
        }

        private T WithService<T>(Func<BrailleCoreClient, T> f)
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

        // ---------------------------------------------------------------- Word

        public IWin32Window Owner()
        {
            try { int h = _app.ActiveWindow.Hwnd; return new Win32Window(new IntPtr(h)); }
            catch { return null; }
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
            return snap;
        }

        private void Status(string text)
        {
            try { _app.StatusBar = text; } catch { }
        }

        public TranslateResult Translate(SourceSnapshot snap)
        {
            var old = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            Status("กำลังแปลอักษรเบรลล์...");
            try
            {
                List<Dictionary<string, object>> rules = LoadDocumentRules((object)snap.Document);
                rules.AddRange(_onceRules);
                return WithService(c => c.Translate(snap.Text, _settings.ToProfile(), rules, new[] { "brf", "pef", "unicode" }, snap.Title));
            }
            finally { Cursor.Current = old; Status(""); }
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
            dynamic r = snap.Document.Range(snap.BaseStart + start, snap.BaseStart + start + Math.Max(0, length));
            r.Select();
            try { snap.Document.Activate(); } catch { }
        }

        // ---------------------------------------------------------------- corrections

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
            bool saved = Correct(Owner(), (object)doc, WordText.Normalize(word).Trim());
            if (saved)
                MessageBox.Show(Owner(), "บันทึกคำแก้แล้ว จะใช้ในการแปลครั้งต่อไป", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>Shows the correction dialog and stores the rule. Returns true when a rule was saved.</summary>
        public bool Correct(IWin32Window owner, object doc, string word)
        {
            using (var f = new CorrectionForm(word, _settings.Table))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                Apply(doc, f.Word, f.IsBraille, f.Value, f.Scope);
                return true;
            }
        }

        public void Apply(object doc, string word, bool braille, string value, string scope)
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
                    List<Dictionary<string, object>> list = LoadDocumentRules(doc);
                    list.RemoveAll(r => Same(r, word, braille));
                    list.Add(Rule(word, braille, result, "Document"));
                    SaveDocumentRules(doc, list);
                    break;
                default:
                    WithService(c => braille
                        ? c.AddBrailleCorrection(word, dots, _settings.Table, scope)
                        : c.AddTextCorrection(word, result, scope));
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

        // ---------------------------------------------------------------- output

        public void EmbossDirect() { var s = Capture(); Emboss(Owner(), Translate(s), s.Title); }
        public void InkPrintDirect() { var s = Capture(); InkPrint(s, Translate(s)); }
        public void SaveDirect(string kind) { var s = Capture(); Save(Owner(), Translate(s), kind, s); }

        public void Emboss(IWin32Window owner, TranslateResult res, string title)
        {
            if (string.IsNullOrWhiteSpace(_settings.Embosser))
            {
                MessageBox.Show(owner, "ยังไม่ได้เลือกเครื่องพิมพ์อักษรเบรลล์ — เลือกได้ในหน้าตั้งค่า", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowSettings(owner);
                if (string.IsNullOrWhiteSpace(_settings.Embosser)) return;
            }
            var msg = string.Format("ส่งอักษรเบรลล์ {0} หน้า ไปยัง \"{1}\" จำนวน {2} ชุด?", res.PageCount, _settings.Embosser, _settings.Copies);
            if (res.Review.Count > 0) msg += string.Format("\n\nมี {0} คำที่ควรตรวจก่อนพิมพ์", res.Review.Count);
            if (res.HardSplits > 0) msg += string.Format("\nมีการตัดกลางคำ {0} ครั้ง", res.HardSplits);
            if (MessageBox.Show(owner, msg, Caption, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var data = Encoding.ASCII.GetBytes(res.Brf ?? "");
            for (int i = 0; i < Math.Max(1, _settings.Copies); i++) RawPrinter.Send(_settings.Embosser, title + " (อักษรเบรลล์)", data);
            MessageBox.Show(owner, "ส่งงานพิมพ์อักษรเบรลล์แล้ว", Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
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

        public void InkPrint(SourceSnapshot snap, TranslateResult res)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ThaiBrailleStudio");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, SafeName(Path.GetFileNameWithoutExtension(snap.Title)) + " - อักษรเบรลล์.rtf");
            File.WriteAllText(path, BuildInkRtf(snap, res, _settings), Encoding.ASCII);
            _app.Documents.Open(FileName: path, ConfirmConversions: false, AddToRecentFiles: false);
            Status("เปิดตัวอย่างอักษรเบรลล์สำหรับเครื่องพิมพ์ปกติแล้ว กด Ctrl+P เพื่อพิมพ์");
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
                    default: File.WriteAllText(d.FileName, res.Brf ?? "", Encoding.ASCII); break;
                }
            }
        }

        private static string SafeName(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "เอกสาร" : s;
        }

        // ---------------------------------------------------------------- settings, about, errors

        public void ShowSettings() { ShowSettings(Owner()); }

        public void ShowSettings(IWin32Window owner)
        {
            using (var f = new SettingsForm(_settings))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return;
                var old = _settings.ServerPath;
                _settings = f.Result;
                SettingsStore.Save(_settings);
                if (old != _settings.ServerPath && _client != null) { _client.Dispose(); _client = null; }
            }
        }

        public void ShowAbout()
        {
            var v = typeof(AddinController).Assembly.GetName().Version;
            var sb = new StringBuilder();
            sb.AppendLine("Thai Braille Studio สำหรับ Microsoft Word");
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
            MessageBox.Show(Owner(), sb.ToString(), Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public void ShowError(Exception ex)
        {
            var e = ex.GetBaseException();
            var msg = e is BrailleCoreException || e is InvalidOperationException || e is ArgumentException || e is FileNotFoundException
                ? e.Message : "เกิดข้อผิดพลาด: " + e.Message;
            MessageBox.Show(Owner(), msg, Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public void Dispose()
        {
            if (_client != null) { _client.Dispose(); _client = null; }
        }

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

            var src = WordText.Normalize("อักษรเบรลล์\rภาษาไทย\a");
            check(src.Length == "อักษรเบรลล์\rภาษาไทย\a".Length, "Word text keeps offsets");

            var exe = FindServer(SettingsStore.Load());
            log.AppendLine("server " + exe);
            using (var c = new BrailleCoreClient(BrailleCoreClient.DefaultPipeName + ".selftest", exe, 4000))
            {
                var res = c.Translate(src, new AddinSettings().ToProfile(), null, new[] { "brf", "pef", "unicode" }, "selftest");
                check(res.PageCount >= 1 && !string.IsNullOrEmpty(res.Brf), "translate through tbs serve");
                var snap = new SourceSnapshot { Text = src, Title = "selftest.docx" };
                var rtf = BuildInkRtf(snap, res, new AddinSettings());
                check(rtf.StartsWith("{\\rtf1") && rtf.Contains("\\u10"), "ink print RTF");
                try { c.Call("shutdown"); } catch { }
            }
            return log.ToString();
        }
    }
}
