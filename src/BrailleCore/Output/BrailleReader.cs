using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Output;

/// <summary>
/// Reads embosser files back into paragraphs of braille cells: BRF (Braille ASCII, form feed between pages),
/// PEF (rows of Unicode braille) and Unicode braille text. Page-number lines are dropped, centred lines become
/// headings, an indented line starts a paragraph and the lines of a paragraph are joined again.
/// </summary>
public static class BrailleReader
{
    public sealed record Paragraph(List<string> Lines, bool Heading, bool PrintPage = false) { public string Cells => string.Join("\u2800", Lines); }

    public static List<List<string>> ReadPages(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var bytes = File.ReadAllBytes(path);
        if (ext == ".pef")
        {
            var doc = XDocument.Load(new MemoryStream(bytes));
            return doc.Descendants().Where(e => e.Name.LocalName == "page")
                .Select(pg => pg.Descendants().Where(e => e.Name.LocalName == "row").Select(r => r.Value).ToList()).ToList();
        }
        var text = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
        bool unicode = text.Any(c => c >= '⠀' && c <= '⣿');
        var pages = new List<List<string>>();
        foreach (var page in text.Replace("\r", "").Split('\f'))
        {
            var lines = page.Split('\n').ToList();
            while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            pages.Add(lines.Select(l => unicode ? l.Replace(' ', '⠀') : FromBrf(l)).ToList());
        }
        while (pages.Count > 0 && pages[^1].Count == 0) pages.RemoveAt(pages.Count - 1);
        return pages;
    }

    public static string FromBrf(string line)
    {
        var sb = new StringBuilder(line.Length);
        foreach (var ch in line)
        {
            int i = BrailleAscii.Table.IndexOf(char.ToUpperInvariant(ch));
            sb.Append(i < 0 ? '⠀' : (char)(0x2800 + i));
        }
        return sb.ToString();
    }

    private const string Num = "⠠?⠼[⠁⠃⠉⠙⠑⠋⠛⠓⠊⠚]+";

    public static List<Paragraph> Paragraphs(List<List<string>> pages, int indent = 2)
    {
        var paras = new List<Paragraph>();
        var all = pages.SelectMany(p => p).Select(l => l.TrimEnd('⠀')).Where(l => l.Length > 0).ToList();
        int width = all.Select(l => l.Length).DefaultIfEmpty(40).Max();
        // The left margin: the smallest indent of the text lines (page numbers sit far right and do not count).
        var leads = all.Select(l => l.Length - l.TrimStart('⠀').Length).Where(n => n < width / 2).ToList();
        int margin = leads.DefaultIfEmpty(0).Min();
        // Every line a paragraph start (one-line paragraphs): the smallest indent includes the paragraph indent.
        if (margin >= indent && !leads.Contains(margin + indent)) margin -= indent;
        List<string>? cur = null;
        int prevEnd = 0;
        void Flush() { if (cur != null && cur.Count > 0) paras.Add(new Paragraph(cur, false)); cur = null; }
        foreach (var page in pages)
        {
            int first = page.FindIndex(l => l.Trim('⠀').Length > 0), last = page.FindLastIndex(l => l.Trim('⠀').Length > 0);
            for (int li = 0; li < page.Count; li++)
            {
                var raw = page[li].TrimEnd('⠀');
                var body = raw.TrimStart('⠀');
                int lead = raw.Length - body.Length - margin;
                if (body.Length == 0) { Flush(); continue; }
                // page numbers: first or last line of the page, digits only at the right (a print page number may
                // stand at the left of the same line)
                bool edge = li == first || li == last;
                if (edge && Regex.IsMatch(body, "^" + Num + "$")) continue;   // alone: at the left or the right
                if (edge && Regex.IsMatch(body, "^" + Num + "⠀{3,}" + Num + "$")) continue;
                // print page change line: dots 3-6 across, then the print page number → [[หน้า n]]
                var pp = Regex.Match(body, "^⠤{3,}⠀(.+)$");
                if (pp.Success) { Flush(); paras.Add(new Paragraph(new List<string> { pp.Groups[1].Value }, false, PrintPage: true)); continue; }
                if (lead > indent + 1 && Math.Abs(lead - (width - raw.Length)) <= 2)
                {
                    Flush(); paras.Add(new Paragraph(new List<string> { body }, true)); continue;   // centred: heading
                }
                if (lead == indent || cur == null) { Flush(); cur = new List<string> { body }; prevEnd = raw.Length; continue; }
                // A line at the left margin continues the paragraph only if the line above was (nearly) full:
                // after a short line it is a new flush-left paragraph (lists, addresses, automatic layout).
                int firstUnit = body.IndexOf('⠀'); if (firstUnit < 0) firstUnit = body.Length;
                if (prevEnd + 1 + Math.Min(firstUnit, 10) <= width) { Flush(); cur = new List<string> { body }; prevEnd = raw.Length; continue; }
                cur.Add(body);   // continuation: the formatter broke the line at a space or between Thai words
                prevEnd = raw.Length;
            }
        }
        Flush();
        return paras;
    }

    /// <summary>Back-translates a BRF / PEF / Unicode braille file into text with Markdown headings.</summary>
    public static string BackTranslateFile(string path, BackTranslator bt) => ReadBack(path, bt).Text;

    /// <summary>A braille file read back: the text, words to check (Thai or English?), and how many lines came from
    /// the print text kept with the file.</summary>
    public sealed record BackFile(string Text, IReadOnlyList<BackTranslator.Review> Reviews, int FromSource, int Lines);

    /// <param name="rules">Remembered readings (cells → text), see <see cref="BackTranslator.DecodeDetailed"/>.</param>
    public static BackFile ReadBack(string path, BackTranslator bt, IReadOnlyDictionary<string, string>? rules = null)
    {
        var source = SourceMap.For(path);
        int taken = 0, total = 0;
        var reviews = new List<BackTranslator.Review>();
        var sb = new StringBuilder();
        foreach (var p in Paragraphs(ReadPages(path)))
        {
            // each line on its own, then joined: Thai to Thai without a space (lines break between Thai words
            // without one), anything else with a space (the line was broken at a space)
            var text = new StringBuilder();
            foreach (var line in p.Lines)
            {
                total++;
                string t;
                if (source is not null && source.TryTake(line, out var kept)) { t = kept; taken++; }
                else { var d = bt.DecodeDetailed(line, rules); t = d.Text; reviews.AddRange(d.Reviews); }
                if (t.Length == 0) continue;
                if (text.Length > 0 && !(IsThai(text[text.Length - 1]) && IsThai(t[0]))) text.Append(' ');
                text.Append(t);
            }
            if (text.Length == 0) continue;
            if (p.PrintPage) { sb.Append("[[หน้า ").Append(text.ToString().Trim()).Append("]]\n"); continue; }
            if (p.Heading) sb.Append("# ");
            sb.Append(text).Append('\n');
        }
        return new BackFile(sb.ToString().TrimEnd('\n'), reviews, taken, total);
    }

    private static bool IsThai(char c) => c >= '\u0E01' && c <= '\u0E5B';
}
