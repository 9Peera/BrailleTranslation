using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.Client;
using ThaiBraille.WordAddin;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.Studio
{
    /// <summary>Host for plain text: document corrections are kept in "&lt;file&gt;.braille-rules.json" beside the file.</summary>
    public sealed class StudioHost : BrailleHost
    {
        public const string RulesSuffix = ".braille-rules.json";
        private readonly IWin32Window _owner;
        private readonly List<Dictionary<string, object>> _unsavedDocRules = new List<Dictionary<string, object>>();

        public StudioHost(IWin32Window owner) { _owner = owner; }

        /// <summary>The program Studio was started from (Notepad++, Send to…), for problem reports.</summary>
        public string App { get; set; }
        public override string AppName { get { return string.IsNullOrEmpty(App) ? "Thai Braille Studio" : App + " → Thai Braille Studio"; } }

        public override IWin32Window Owner() { return _owner; }

        private static string RulesPath(SourceSnapshot snap)
        {
            return string.IsNullOrEmpty(snap.FilePath) ? null : snap.FilePath + RulesSuffix;
        }

        public override List<Dictionary<string, object>> LoadDocRules(SourceSnapshot snap)
        {
            var path = RulesPath(snap);
            var list = new List<Dictionary<string, object>>();
            if (path == null) { list.AddRange(_unsavedDocRules); return list; }
            try
            {
                if (File.Exists(path))
                {
                    var arr = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as List<object>;
                    if (arr != null) list.AddRange(arr.OfType<Dictionary<string, object>>());
                }
            }
            catch { }
            return list;
        }

        public override void SaveDocRules(SourceSnapshot snap, List<Dictionary<string, object>> rules)
        {
            var path = RulesPath(snap);
            if (path == null) { _unsavedDocRules.Clear(); _unsavedDocRules.AddRange(rules); return; }
            File.WriteAllText(path, MiniJson.Write(rules.Cast<object>().ToList()), new UTF8Encoding(false));
        }

        public override void InkPrint(SourceSnapshot snap, TranslateResult res)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ThaiBrailleStudio");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, SafeName(Path.GetFileNameWithoutExtension(snap.Title)) + " - อักษรเบรลล์.rtf");
            File.WriteAllText(path, BuildInkRtf(snap, res, _settings), Encoding.ASCII);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });   // Word or WordPad: print with Ctrl+P
        }
    }
}
