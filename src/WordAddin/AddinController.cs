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
            return snap;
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
