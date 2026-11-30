using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>
    /// A backup (.tbsbackup, a zip): the settings and one's own corrections, to move to a new computer or to keep.
    /// The Typhoon API key is never put in it (it is kept encrypted for one Windows user only).
    /// </summary>
    public static class Backup
    {
        public const string Extension = ".tbsbackup";
        public const string Filter = "ข้อมูลสำรอง Thai Braille Studio (*.tbsbackup)|*.tbsbackup";
        private const string SettingsEntry = "settings.tsv", RulesEntry = "corrections.json", InfoEntry = "about.txt";

        /// <summary>Settings that belong to one computer, not to the person: not restored on another computer.</summary>
        public static readonly string[] MachineOnly = { "ServerPath", "TesseractPath", "Embosser", "LastUpdateCheck" };

        public sealed class Contents
        {
            public Dictionary<string, string> Settings = new Dictionary<string, string>();
            public string RulesJson;     // null = none in the backup
            public string About = "";
        }

        public static void Write(string zipPath, IDictionary<string, string> settings, string rulesJson, string about)
        {
            var tmp = zipPath + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var sb = new StringBuilder();
                foreach (var kv in settings.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (kv.Key.IndexOf("Key", StringComparison.OrdinalIgnoreCase) >= 0 && kv.Key.IndexOf("Shortcut", StringComparison.OrdinalIgnoreCase) < 0) continue;   // never an API key
                    sb.Append(kv.Key).Append('\t').Append(Escape(kv.Value)).Append('\n');
                }
                Put(zip, SettingsEntry, sb.ToString());
                if (rulesJson != null) Put(zip, RulesEntry, rulesJson);
                Put(zip, InfoEntry, about ?? "");
            }
            if (File.Exists(zipPath)) File.Delete(zipPath);
            File.Move(tmp, zipPath);
        }

        public static Contents Read(string zipPath)
        {
            var c = new Contents();
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var s = zip.GetEntry(SettingsEntry);
                if (s == null) throw new InvalidDataException("ไฟล์นี้ไม่ใช่ข้อมูลสำรองของ Thai Braille Studio");
                foreach (var line in Get(s).Split('\n'))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) c.Settings[line.Substring(0, tab)] = Unescape(line.Substring(tab + 1));
                }
                var r = zip.GetEntry(RulesEntry);
                if (r != null) c.RulesJson = Get(r);
                var a = zip.GetEntry(InfoEntry);
                if (a != null) c.About = Get(a);
            }
            return c;
        }

        /// <summary>The backup's settings over the current ones; what belongs to this computer stays as it is.</summary>
        public static Dictionary<string, string> Merge(IDictionary<string, string> current, IDictionary<string, string> backup)
        {
            var d = new Dictionary<string, string>(current);
            foreach (var kv in backup)
                if (!MachineOnly.Contains(kv.Key)) d[kv.Key] = kv.Value;
            return d;
        }

        public static string DefaultName(DateTime now) { return "ThaiBrailleStudio-" + now.ToString("yyyy-MM-dd") + Extension; }

        private static void Put(ZipArchive zip, string name, string text)
        {
            using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(text);
        }

        private static string Get(ZipArchiveEntry e)
        {
            using (var r = new StreamReader(e.Open(), Encoding.UTF8)) return r.ReadToEnd();
        }

        private static string Escape(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t"); }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char n = s[++i];
                sb.Append(n == 'n' ? '\n' : n == 'r' ? '\r' : n == 't' ? '\t' : n);
            }
            return sb.ToString();
        }
    }
}
