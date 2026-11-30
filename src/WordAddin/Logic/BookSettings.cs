#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>
    /// Book production (หนังสือ): cover, contents, volumes and who produced it. Kept with the document (Word: a
    /// document variable inside the file; elsewhere: the settings); producer, transcriber and proofreader are kept
    /// in the settings too, as they stay the same from book to book.
    /// </summary>
    public sealed class BookSettings
    {
        public bool Cover, Contents, RestartNumbers;
        public int ContentsLevels = 2, VolumePages;
        public string Title = "", Author = "", Producer = "", Transcriber = "", Proofreader = "", Year = "", Note = "";

        public bool Enabled => Cover || Contents || VolumePages > 0 || !string.IsNullOrWhiteSpace(Note);

        /// <summary>Typical volume sizes (braille pages of text) offered in the window.</summary>
        public static readonly int[] VolumeChoices = { 0, 40, 50, 60, 70, 80, 100 };

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "cover", Cover }, { "contents", Contents }, { "contentsLevels", ContentsLevels }, { "volumePages", VolumePages },
                { "restartNumbers", RestartNumbers }, { "title", Title ?? "" }, { "author", Author ?? "" }, { "producer", Producer ?? "" },
                { "transcriber", Transcriber ?? "" }, { "proofreader", Proofreader ?? "" }, { "year", Year ?? "" }, { "note", Note ?? "" },
            };
        }

        /// <summary>One line per field, "key=value" with \n and \\ escaped (a Word document variable or a settings value).</summary>
        public string Serialize()
        {
            var ci = CultureInfo.InvariantCulture;
            var d = new[]
            {
                ("cover", Cover ? "1" : "0"), ("contents", Contents ? "1" : "0"), ("levels", ContentsLevels.ToString(ci)),
                ("volume", VolumePages.ToString(ci)), ("restart", RestartNumbers ? "1" : "0"), ("title", Title), ("author", Author),
                ("producer", Producer), ("transcriber", Transcriber), ("proofreader", Proofreader), ("year", Year), ("note", Note),
            };
            return string.Join("\n", d.Select(x => x.Item1 + "=" + Esc(x.Item2 ?? "")));
        }

        public static BookSettings Parse(string text)
        {
            var b = new BookSettings();
            if (string.IsNullOrEmpty(text)) return b;
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = Unesc(line.Substring(eq + 1));
                int n;
                switch (k)
                {
                    case "cover": b.Cover = v == "1"; break;
                    case "contents": b.Contents = v == "1"; break;
                    case "levels": if (int.TryParse(v, out n)) b.ContentsLevels = Math.Max(1, Math.Min(3, n)); break;
                    case "volume": if (int.TryParse(v, out n)) b.VolumePages = Math.Max(0, Math.Min(1000, n)); break;
                    case "restart": b.RestartNumbers = v == "1"; break;
                    case "title": b.Title = v; break;
                    case "author": b.Author = v; break;
                    case "producer": b.Producer = v; break;
                    case "transcriber": b.Transcriber = v; break;
                    case "proofreader": b.Proofreader = v; break;
                    case "year": b.Year = v; break;
                    case "note": b.Note = v; break;
                }
            }
            return b;
        }

        public BookSettings Clone() { return Parse(Serialize()); }

        /// <summary>The current Buddhist-era year (ปี พ.ศ.), the default for a new book.</summary>
        public static string ThaiYear() { return (DateTime.Now.Year + 543).ToString(CultureInfo.InvariantCulture); }

        private static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n"); }

        private static string Unesc(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1] == 'n' ? '\n' : s[i + 1]); i++; }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>Word paragraph styles → the translator's paragraph styles, one per line of the captured text.</summary>
    public static class WordStyles
    {
        /// <summary>A Word paragraph: start in the captured text, outline level (1–9 heading, 10 body), list type/level, quote style.</summary>
        public struct Para { public int Start, Outline, ListType, ListLevel; public bool Quote; }

        /// <summary>
        /// Styles per line of <paramref name="text"/>. Null when the document uses no heading, list or quote styles:
        /// the translator then guesses the layout itself (documents formatted by hand).
        /// </summary>
        public static List<string> Build(string text, IEnumerable<Para> paras)
        {
            int lineCount = 1;
            foreach (var ch in text) if (ch == '\n') lineCount++;
            var styles = Enumerable.Repeat("Body", lineCount).ToList();
            bool any = false;
            int pos = 0, line = 0;
            foreach (var p in paras.OrderBy(x => x.Start))
            {
                int start = Math.Max(0, Math.Min(text.Length, p.Start));
                while (pos < start) { if (text[pos] == '\n') line++; pos++; }
                if (line >= lineCount) break;
                string s = null;
                if (p.Outline >= 1 && p.Outline <= 9) s = p.Outline == 1 ? "Heading1" : p.Outline == 2 ? "Heading2" : "Heading3";
                else if (p.ListType != 0) s = "List" + Math.Max(1, Math.Min(3, p.ListLevel));
                else if (p.Quote) s = "Block";
                if (s != null) { styles[line] = s; any = true; }
            }
            return any ? styles : null;
        }
    }
}
