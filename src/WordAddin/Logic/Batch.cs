using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>
    /// Which pages to emboss: "" or "ทั้งหมด" = all; "5-" = from page 5 on (to go on after a stop);
    /// "3, 7, 12-14" = only these (to reprint damaged pages). A page is its number on the braille page
    /// (ก2 for the preliminary pages) when the pages have numbers, otherwise its place in the file.
    /// </summary>
    public static class PageRange
    {
        public static bool IsAll(string text)
        {
            var t = (text ?? "").Trim();
            return t.Length == 0 || t == "ทั้งหมด" || t.Equals("all", StringComparison.OrdinalIgnoreCase) || t == "*";
        }

        /// <summary>The 0-based pages chosen, in order, without repeats. Throws FormatException with a Thai message.</summary>
        public static List<int> Parse(string text, int pageCount, IList<string> labels = null)
        {
            if (pageCount <= 0) return new List<int>();
            if (IsAll(text)) return Enumerable.Range(0, pageCount).ToList();
            var chosen = new SortedSet<int>();
            foreach (var raw in text.Replace('،', ',').Replace(';', ',').Replace('–', '-').Split(','))
            {
                var part = raw.Trim().Replace("หน้า", "").Trim();
                if (part.Length == 0) continue;
                int dash = part.IndexOf('-');
                if (dash >= 0)
                {
                    var a = part.Substring(0, dash).Trim();
                    var b = part.Substring(dash + 1).Trim();
                    int from = a.Length == 0 ? 0 : Index(a, pageCount, labels);
                    int to = b.Length == 0 ? pageCount - 1 : Index(b, pageCount, labels);
                    if (to < from) throw new FormatException("ช่วงหน้า \"" + part + "\" กลับด้าน (หน้าแรกต้องมาก่อน)");
                    for (int i = from; i <= to; i++) chosen.Add(i);
                }
                else chosen.Add(Index(part, pageCount, labels));
            }
            if (chosen.Count == 0) throw new FormatException("ยังไม่ได้ระบุหน้า");
            return chosen.ToList();
        }

        private static int Index(string token, int pageCount, IList<string> labels)
        {
            if (labels != null)
            {
                var hits = Enumerable.Range(0, Math.Min(pageCount, labels.Count)).Where(i => labels[i] == token).ToList();
                if (hits.Count >= 1) return hits[0];
                if (!IsNumber(token)) throw new FormatException("ไม่มีหน้า \"" + token + "\"");
            }
            int n;
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out n))
                throw new FormatException("\"" + token + "\" ไม่ใช่เลขหน้า (เขียนเช่น 5, 3-8, 12- หรือ ก2)");
            if (n < 1 || n > pageCount) throw new FormatException("ไม่มีหน้า " + n + " (มี " + pageCount + " หน้า)");
            return n - 1;
        }

        private static bool IsNumber(string s) { return s.Length > 0 && s.All(char.IsDigit); }

        /// <summary>A short description: "ทั้งหมด 24 หน้า", "หน้า 5–24 (20 หน้า)", "3 หน้า: 3, 7, 12".</summary>
        public static string Describe(List<int> pages, int pageCount, IList<string> labels = null)
        {
            Func<int, string> name = i => labels != null && i < labels.Count && !string.IsNullOrEmpty(labels[i]) ? labels[i] : (i + 1).ToString(CultureInfo.InvariantCulture);
            if (pages.Count == pageCount) return "ทั้งหมด " + pageCount + " หน้า";
            bool run = pages.Count > 1 && pages.Last() - pages.First() == pages.Count - 1;
            if (run) return string.Format("หน้า {0}–{1} ({2} หน้า)", name(pages.First()), name(pages.Last()), pages.Count);
            return pages.Count + " หน้า: " + string.Join(", ", pages.Take(12).Select(name)) + (pages.Count > 12 ? " …" : "");
        }
    }

    /// <summary>BRF files as pages (separated by form feeds).</summary>
    public static class BrfPages
    {
        public static List<string> Split(string brf)
        {
            var pages = (brf ?? "").Split('\f').ToList();
            // a form feed at the very end closes the last page; it is not an empty page
            while (pages.Count > 1 && pages[pages.Count - 1].Trim('\r', '\n').Length == 0) pages.RemoveAt(pages.Count - 1);
            return pages;
        }

        /// <summary>
        /// The page margins for embossing a file made "as you see" (ตามที่เห็น): <paramref name="top"/> blank lines
        /// above each page and <paramref name="left"/> blank cells before each line with braille on it.
        /// </summary>
        public static string AddMargins(string brf, int top, int left)
        {
            if (top <= 0 && left <= 0) return brf ?? "";
            var pad = new string(' ', Math.Max(0, left));
            var pages = Split(brf).Select(pg =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < top; i++) sb.Append("\r\n");
                var lines = pg.Replace("\r", "").Split('\n').ToList();
                if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                foreach (var l in lines) sb.Append(l.Length > 0 ? pad + l : l).Append("\r\n");
                return sb.ToString();
            });
            return string.Join("\f", pages);
        }

        /// <summary>Only the chosen pages (0-based), as one BRF.</summary>
        public static string Select(string brf, IEnumerable<int> pages)
        {
            var all = Split(brf);
            var keep = pages.Where(i => i >= 0 && i < all.Count).Select(i => all[i].TrimStart('\r', '\n').TrimEnd('\r', '\n')).ToList();
            return keep.Count == 0 ? "" : string.Join("\r\n\f", keep) + "\r\n\f";
        }
    }

    /// <summary>One file of a batch: where it came from, what was made, and what has gone to the embosser.</summary>
    public sealed class BatchItem
    {
        public string Source = "", Brf = "", Status = "รอแปล", Error = "";
        public int Pages;
        public string Printed = "";      // pages sent to the embosser ("ทั้งหมด", "1-12", "3, 7")
        public string PrintedAt = "";    // yyyy-MM-dd HH:mm
        public string Name { get { return Path.GetFileName(Source); } }
    }

    /// <summary>
    /// A batch: files translated into an output folder, with a list (batch.tsv) of what was printed,
    /// so the work can go on another day — after a paper jam, from the page that went wrong.
    /// </summary>
    public static class BatchList
    {
        public const string FileName = "batch.tsv";
        public static readonly string[] Inputs = { ".docx", ".txt", ".md", ".html", ".htm", ".epub", ".xml", ".pdf", ".rtf", ".odt", ".jpg", ".jpeg", ".png", ".tif", ".tiff" };

        /// <summary>Files of a folder (and its sub-folders) the batch can translate, in name order.</summary>
        public static List<string> FilesIn(string folder, bool subfolders)
        {
            return Directory.EnumerateFiles(folder, "*", subfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(f => Inputs.Contains(Path.GetExtension(f).ToLowerInvariant()) && !Path.GetFileName(f).StartsWith("~$"))
                .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The BRF name for a source; files of the same name from different folders get (2), (3)….</summary>
        public static string OutputFor(string source, string outFolder, ICollection<string> taken)
        {
            var stem = Path.GetFileNameWithoutExtension(source);
            var path = Path.Combine(outFolder, stem + ".brf");
            for (int n = 2; taken.Contains(path, StringComparer.OrdinalIgnoreCase); n++) path = Path.Combine(outFolder, stem + " (" + n + ").brf");
            taken.Add(path);
            return path;
        }

        public static void Save(string outFolder, IEnumerable<BatchItem> items)
        {
            var sb = new StringBuilder("# Thai Braille Studio batch\tsource\tbrf\tpages\tstatus\tprinted\tprintedAt\n");
            foreach (var i in items)
                sb.Append(string.Join("\t", new[] { "item", i.Source, i.Brf, i.Pages.ToString(CultureInfo.InvariantCulture), i.Status, i.Printed, i.PrintedAt }.Select(Clean))).Append('\n');
            File.WriteAllText(Path.Combine(outFolder, FileName), sb.ToString(), new UTF8Encoding(true));
        }

        public static List<BatchItem> Load(string outFolder)
        {
            var path = Path.Combine(outFolder, FileName);
            var list = new List<BatchItem>();
            if (!File.Exists(path)) return list;
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                var f = line.Split('\t');
                if (f.Length < 7 || f[0] != "item") continue;
                int pages; int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out pages);
                list.Add(new BatchItem { Source = f[1], Brf = f[2], Pages = pages, Status = f[4], Printed = f[5], PrintedAt = f[6] });
            }
            return list;
        }

        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace("\r", ""); }
    }
}
