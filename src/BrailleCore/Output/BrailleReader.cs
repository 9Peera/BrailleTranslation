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
    public sealed record Paragraph(List<string> Lines, bool Heading) { public string Cells => string.Join("\u2800", Lines); }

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

    public static List<Paragraph> Paragraphs(List<List<string>> pages, int indent = 2)
    {
        var paras = new List<Paragraph>();
        int width = pages.SelectMany(p => p).Select(l => l.TrimEnd('⠀').Length).DefaultIfEmpty(40).Max();
        List<string>? cur = null;
        void Flush() { if (cur != null && cur.Count > 0) paras.Add(new Paragraph(cur, false)); cur = null; }
        foreach (var page in pages)
            for (int li = 0; li < page.Count; li++)
            {
                var raw = page[li].TrimEnd('⠀');
                var body = raw.TrimStart('⠀');
                int lead = raw.Length - body.Length;
                if (body.Length == 0) { Flush(); continue; }
                // page number: far to the right, digits only, first or last line of the page
                bool edge = li == 0 || li == page.Count - 1;
                if (edge && lead >= width / 2 && Regex.IsMatch(body, "^⠠?⠼[⠁⠃⠉⠙⠑⠋⠛⠓⠊⠚]+$")) continue;
                if (lead > indent + 1 && Math.Abs(lead - (width - raw.Length)) <= 2)
                {
                    Flush(); paras.Add(new Paragraph(new List<string> { body }, true)); continue;   // centred: heading
                }
                if (lead == indent || cur == null) { Flush(); cur = new List<string> { body }; continue; }
                cur.Add(body);   // continuation: the formatter broke the line at a space or between Thai words
            }
        Flush();
        return paras;
    }

    /// <summary>Back-translates a BRF / PEF / Unicode braille file into text with Markdown headings.</summary>
    public static string BackTranslateFile(string path, BackTranslator bt)
    {
        var sb = new StringBuilder();
        foreach (var p in Paragraphs(ReadPages(path)))
        {
            // each line on its own, then joined: Thai to Thai without a space (lines break between Thai words
            // without one), anything else with a space (the line was broken at a space)
            var text = new StringBuilder();
            foreach (var line in p.Lines)
            {
                var t = bt.Decode(line);
                if (t.Length == 0) continue;
                if (text.Length > 0 && !(IsThai(text[text.Length - 1]) && IsThai(t[0]))) text.Append(' ');
                text.Append(t);
            }
            if (text.Length == 0) continue;
            if (p.Heading) sb.Append("# ");
            sb.Append(text).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    private static bool IsThai(char c) => c >= '\u0E01' && c <= '\u0E5B';
}
