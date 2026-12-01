using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin
{
    /// <summary>
    /// Entry point Word loads (ProgID ThaiBrailleStudio.WordAddin, registered per user by install-word-addin.ps1).
    /// Ribbon callbacks are found by name through IDispatch, so they must stay public with these signatures.
    /// </summary>
    [ComVisible(true), Guid(ClassId), ProgId(ProgIdName), ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class Connect : IDTExtensibility2, IRibbonExtensibility
    {
        public const string ClassId = "6F1E7B2C-3D4A-4B8E-9C21-5A7D0E3F9B41";
        public const string ProgIdName = "ThaiBrailleStudio.WordAddin";

        private AddinController _ctl;
        private KeyboardShortcut _printPageKey, _headerKey;

        public void OnConnection(object Application, ext_ConnectMode ConnectMode, object AddInInst, ref Array custom)
        {
            _ctl = new AddinController(Application);
            try { _printPageKey = new KeyboardShortcut(() => _ctl == null ? "" : _ctl.Settings.PrintPageShortcut, () => Run(c => c.InsertPrintPage())); }
            catch { }   // no shortcut, the ribbon button still works
            try { _headerKey = new KeyboardShortcut(() => _ctl == null ? "" : _ctl.Settings.HeaderShortcut, () => Run(c => c.InsertRunningHead())); }
            catch { }
            // once a week, a minute after Word starts: a newer Thai Braille Studio on GitHub Releases?
            try { _ctl.CheckForUpdatesInBackground(() => _ctl == null ? null : _ctl.Owner()); } catch { }
        }

        public void OnDisconnection(ext_DisconnectMode RemoveMode, ref Array custom)
        {
            if (_printPageKey != null) { _printPageKey.Dispose(); _printPageKey = null; }
            if (_headerKey != null) { _headerKey.Dispose(); _headerKey = null; }
            if (_ctl != null) { _ctl.Dispose(); _ctl = null; }
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        public void OnAddInsUpdate(ref Array custom) { }
        public void OnStartupComplete(ref Array custom) { }
        public void OnBeginShutdown(ref Array custom) { }

        public string GetCustomUI(string RibbonID)
        {
            return RibbonXml();
        }

        public static string RibbonXml()
        {
            using (var s = typeof(Connect).Assembly.GetManifestResourceStream("ThaiBraille.WordAddin.Ribbon.xml"))
            using (var r = new StreamReader(s))
                return r.ReadToEnd();
        }

        // ---- ribbon callbacks ----
        public void OnRibbonLoad(object ribbon) { }
        public void OnTranslate(object control) { Run(c => c.TranslateAndPreview()); }
        public void OnCorrectWord(object control) { Run(c => c.CorrectSelectedWord()); }
        public void OnInsertPrintPage(object control) { Run(c => c.InsertPrintPage()); }
        public void OnInsertRunningHead(object control) { Run(c => c.InsertRunningHead()); }
        public void OnTactile(object control) { Run(c => c.TactileGraphics()); }
        public void OnPictures(object control) { Run(c => c.FormatPictures()); }
        public void OnBook(object control) { Run(c => c.BookSettingsForDocument()); }
        public void OnEditor(object control) { Run(c => c.ShowEditor(c.Owner())); }
        public void OnReportProblem(object control) { Run(c => c.ReportProblem()); }
        public void OnEmboss(object control) { Run(c => c.EmbossDirect()); }
        public void OnInkPrint(object control) { Run(c => c.InkPrintDirect()); }
        public void OnSaveBrf(object control) { Run(c => c.SaveDirect("brf")); }
        public void OnSavePef(object control) { Run(c => c.SaveDirect("pef")); }
        public void OnSettings(object control) { Run(c => c.ShowSettings()); }
        public void OnAbout(object control) { Run(c => c.ShowAbout()); }
        public void OnBatch(object control) { Run(c => c.StartBatch(c.Owner())); }
        public void OnTeam(object control) { Run(c => c.ShowTeam(c.Owner())); }
        public void OnBackup(object control) { Run(c => c.ShowBackup(c.Owner())); }
        public void OnCheckUpdates(object control) { Run(c => c.CheckForUpdates(c.Owner())); }
        public void OnHelp(object control) { Run(c => c.ShowHelp(c.Owner())); }
        public void OnTranslation0(object control) { Run(c => c.UseTranslation(Translations.Presets[0])); }
        public void OnTranslation1(object control) { Run(c => c.UseTranslation(Translations.Presets[1])); }
        public void OnTranslation2(object control) { Run(c => c.UseTranslation(Translations.Presets[2])); }
        public void OnTranslation3(object control) { Run(c => c.UseTranslation(Translations.Presets[3])); }
        public void OnTranslation4(object control) { Run(c => c.UseTranslation(Translations.Presets[4])); }
        public void OnTranslation5(object control) { Run(c => c.UseTranslation(Translations.Presets[5])); }
        public void OnTranslation6(object control) { Run(c => c.UseTranslation(Translations.Presets[6])); }

        private void Run(Action<AddinController> action)
        {
            if (_ctl == null) return;
            try { action(_ctl); }
            catch (Exception ex) { _ctl.ShowError(ex); }
        }

        /// <summary>
        /// Used by CI and by "install-word-addin.ps1 -Test": exercises the add-in without Word
        /// (ribbon XML, settings, text mapping, ink RTF and a real translation through tbs serve).
        /// </summary>
        public string SelfTest()
        {
            return AddinController.SelfTest();
        }
    }
}
