using System.Text;
using System.Text.RegularExpressions;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Formatting;

/// <summary>A table cell in the caller's text (Word: Range offsets relative to the captured text).</summary>
public sealed record TableCellSpan(int Start, int Length);

/// <summary>A table the caller found in its text: the region it covers and its cells row by row.</summary>
public sealed record TableRegion(int Start, int Length, IReadOnlyList<IReadOnlyList<TableCellSpan>> Rows, bool HeaderRow = true);

/// <summary>A table's print text: rows of cells, and whether the first row holds the column headings.</summary>
public sealed record TableData(List<List<string>> Rows, bool HeaderRow);

/// <summary>How tables are laid out in braille.</summary>
public enum TableStyle
{
    /// <summary>Columns when the table fits the line, else listed.</summary>
    Auto,
    /// <summary>Always columns (a table too wide is listed anyway, with a check before printing).</summary>
    Columns,
    /// <summary>Each row as a block: its first cell, then "heading: value" for the other cells.</summary>
    Listed,
}

/// <summary>
/// Tables: found in the text (Markdown pipe tables, or regions the program gives — Word tables) and replaced by a
/// [[ตาราง n]] marker of the same length, so positions in the text stay where they were; laid out in braille
/// after translation, in columns when they fit, else as a list of rows.
/// </summary>
public static class Tables
{
    private static readonly Regex PipeRow = new(@"^[ \t]*\|.*\|[ \t]*$", RegexOptions.Compiled);
    private static readonly Regex Separator = new(@"^[ \t]*\|?[ \t]*:?-{2,}:?[ \t]*(\|[ \t]*:?-{2,}:?[ \t]*)*\|?[ \t]*$", RegexOptions.Compiled);

    /// <summary>The text with each table replaced by "[[ตาราง n]]" and blanks (same length), and the tables.</summary>
    public static (string Text, List<TableData> Tables) Extract(string text, IReadOnlyList<TableRegion>? regions = null)
    {
        var tables = new List<TableData>();
        var chars = text.ToCharArray();
        var taken = new bool[text.Length];

        void Replace(int start, int end, TableData t)
        {
            var marker = $"[[ตาราง {tables.Count + 1}]]";
            if (end - start < marker.Length) return;      // too short to carry the marker: leave the text as it is
            tables.Add(t);
            for (int i = start; i < end; i++) { chars[i] = ' '; taken[i] = true; }
            marker.CopyTo(0, chars, start, marker.Length);
        }

        // tables the program found (Word)
        foreach (var r in (regions ?? Array.Empty<TableRegion>()).OrderBy(r => r.Start))
        {
            if (r.Start < 0 || r.Start + r.Length > text.Length || r.Rows.Count == 0) continue;
            var rows = r.Rows.Select(row => row.Select(c =>
                c.Start >= 0 && c.Start + c.Length <= text.Length ? Clean(text.Substring(c.Start, c.Length)) : "").ToList()).ToList();
            if (rows.All(row => row.All(c => c.Length == 0))) continue;
            // the region ends before its last line break, so the text after the table starts a new paragraph
            int end = r.Start + r.Length;
            while (end > r.Start && text[end - 1] == '\n') end--;
            Replace(r.Start, end, new TableData(rows, r.HeaderRow && rows.Count > 1));
        }

        // Markdown pipe tables: two or more lines | a | b |
        var lines = new List<(int Start, int End)>();
        for (int s = 0; s <= text.Length;)
        {
            int e = text.IndexOf('\n', s); if (e < 0) e = text.Length;
            lines.Add((s, e));
            s = e + 1;
        }
        for (int i = 0; i < lines.Count;)
        {
            int j = i;
            while (j < lines.Count && !taken.Skip(lines[j].Start).Take(Math.Max(0, lines[j].End - lines[j].Start)).Any(x => x)
                   && PipeRow.IsMatch(text[lines[j].Start..lines[j].End])) j++;
            if (j - i >= 2)
            {
                var rows = new List<List<string>>();
                bool header = false;
                for (int k = i; k < j; k++)
                {
                    var l = text[lines[k].Start..lines[k].End];
                    if (Separator.IsMatch(l)) { if (rows.Count == 1) header = true; continue; }
                    rows.Add(SplitPipe(l));
                }
                if (rows.Count > 0) Replace(lines[i].Start, lines[j - 1].End, new TableData(rows, header));
                i = j;
            }
            else i = Math.Max(i + 1, j);
        }
        // a table spread over several lines becomes one line of blanks after its marker
        for (int i = 0; i < chars.Length; i++) if (taken[i] && chars[i] == '\n') chars[i] = ' ';
        return (new string(chars), tables);
    }

    private static List<string> SplitPipe(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|') && !t.EndsWith("\\|")) t = t[..^1];
        var cells = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] == '\\' && i + 1 < t.Length && t[i + 1] == '|') { sb.Append('|'); i++; continue; }
            if (t[i] == '|') { cells.Add(Clean(sb.ToString())); sb.Clear(); continue; }
            sb.Append(t[i]);
        }
        cells.Add(Clean(sb.ToString()));
        return cells;
    }

    private static string Clean(string s) => Regex.Replace(s.Replace('\n', ' ').Replace('\r', ' '), @"\s+", " ").Trim();

    /// <summary>
    /// The table in braille, <paramref name="width"/> cells wide. <paramref name="translate"/> gives the braille of a
    /// text wrapped at a width. Returns the lines and whether the table was listed because it was too wide.
    /// </summary>
    public static (List<string> Lines, bool Listed, bool TooWide) Render(TableData t, int width, TableStyle style,
        Func<string, int, List<string>> translate)
    {
        int cols = t.Rows.Max(r => r.Count);
        var cells = t.Rows.Select(r => Enumerable.Range(0, cols).Select(c => c < r.Count && r[c].Length > 0
            ? string.Join(BrailleCells.Blank.ToString(), translate(r[c], 10_000)) : "").ToList()).ToList();
        var widths = Enumerable.Range(0, cols).Select(c => cells.Max(r => r[c].Length)).ToList();
        int total = widths.Sum() + 2 * (cols - 1);
        bool fits = total <= width && cols > 1;
        if (style != TableStyle.Listed && fits)
        {
            var lines = new List<string>();
            for (int r = 0; r < cells.Count; r++)
            {
                var sb = new StringBuilder();
                for (int c = 0; c < cols; c++)
                {
                    sb.Append(cells[r][c]);
                    if (c < cols - 1) sb.Append(BrailleCells.Blank, widths[c] - cells[r][c].Length + 2);
                }
                lines.Add(sb.ToString().TrimEnd(BrailleCells.Blank));
                // a line of dots 2-5 under the column headings
                if (r == 0 && t.HeaderRow)
                {
                    var rule = new StringBuilder();
                    for (int c = 0; c < cols; c++)
                    {
                        rule.Append('⠒', Math.Max(1, widths[c]));
                        if (c < cols - 1) rule.Append(BrailleCells.Blank, 2);
                    }
                    lines.Add(rule.ToString());
                }
            }
            return (lines, false, false);
        }

        // listed: each row's first cell, then "heading: value" for the other cells (indent 2, runover 4)
        var listed = new List<string>();
        var headings = t.HeaderRow ? t.Rows[0] : null;
        foreach (var (row, ri) in t.Rows.Select((r, i) => (r, i)).Skip(t.HeaderRow ? 1 : 0))
        {
            var first = ri < t.Rows.Count && row.Count > 0 ? row[0] : "";
            if (first.Length > 0) listed.AddRange(translate(first, width));
            for (int c = 1; c < cols; c++)
            {
                var value = c < row.Count ? row[c] : "";
                if (value.Length == 0) continue;
                var head = headings is not null && c < headings.Count && headings[c].Length > 0 ? headings[c] : $"คอลัมน์ {c + 1}";
                var wrapped = Wrap(string.Join(BrailleCells.Blank.ToString(), translate(head + ": " + value, 10_000)), width, 2, 4);
                listed.AddRange(wrapped);
            }
        }
        return (listed, true, style == TableStyle.Columns && cols > 1 && !fits);
    }

    /// <summary>Braille text wrapped at blanks: first line indented <paramref name="first"/>, the rest <paramref name="runover"/>.</summary>
    public static List<string> Wrap(string cells, int width, int first, int runover)
    {
        var lines = new List<string>();
        var words = cells.Split(BrailleCells.Blank, StringSplitOptions.RemoveEmptyEntries);
        var cur = new StringBuilder();
        int indent = first;
        foreach (var w0 in words)
        {
            var w = w0;
            while (w.Length > width - indent)
            {
                // a word longer than the line: cut it
                if (cur.Length > 0) { lines.Add(new string(BrailleCells.Blank, indent) + cur); cur.Clear(); indent = runover; }
                int room = Math.Max(1, width - indent);
                lines.Add(new string(BrailleCells.Blank, indent) + w[..room]);
                w = w[room..]; indent = runover;
            }
            if (cur.Length > 0 && indent + cur.Length + 1 + w.Length > width)
            {
                lines.Add(new string(BrailleCells.Blank, indent) + cur);
                cur.Clear(); indent = runover;
            }
            if (cur.Length > 0) cur.Append(BrailleCells.Blank);
            cur.Append(w);
        }
        if (cur.Length > 0) lines.Add(new string(BrailleCells.Blank, indent) + cur);
        return lines;
    }
}
