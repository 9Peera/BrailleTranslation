using System.Text;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Formatting;

/// <summary>Maps a run of cells on a line back to the source text (for routing keys and cursor sync).</summary>
public sealed record CellSpan(int CellStart, int CellLength, int SourceStart, int SourceLength, ReviewFlag Flags, long? RuleId);

public sealed class BrailleLine
{
    public StringBuilder Cells { get; } = new();
    public List<CellSpan> Spans { get; } = new();
    public int Length => Cells.Length;
    public override string ToString() => Cells.ToString();

    /// <summary>Source index for a cell (routing key), or -1.</summary>
    public int SourceAt(int cell) => Spans.FirstOrDefault(s => cell >= s.CellStart && cell < s.CellStart + s.CellLength)?.SourceStart ?? -1;
}

public sealed class BraillePage
{
    public List<BrailleLine> Lines { get; } = new();
}

public sealed class BrailleDocument
{
    public List<BraillePage> Pages { get; } = new();
    public int CellsPerLine { get; init; }
    public int LinesPerPage { get; init; }
    public int LongWordSplits { get; set; }
    public int HardSplits { get; set; }

    public IEnumerable<BrailleLine> AllLines => Pages.SelectMany(p => p.Lines);

    /// <summary>Lines as Unicode braille; with marks, cells of flagged words get dots 7–8 (display/preview only).</summary>
    public IEnumerable<string> Render(bool reviewMarks = false)
    {
        foreach (var line in AllLines)
        {
            if (!reviewMarks) { yield return line.ToString(); continue; }
            var chars = line.ToString().ToCharArray();
            foreach (var s in line.Spans.Where(s => s.Flags != ReviewFlag.None))
                for (int k = s.CellStart; k < s.CellStart + s.CellLength && k < chars.Length; k++)
                    chars[k] = (char)(chars[k] | 0xC0);
            yield return new string(chars);
        }
    }
}

/// <summary>
/// Breaks translated tokens into lines and pages. Lines break only at spaces and between two Thai words
/// (never inside a word). A word longer than a line is split at a syllable boundary; only if none exists
/// is it cut at the line edge (counted in HardSplits for review).
/// </summary>
public sealed class LineFormatter
{
    private readonly BrailleProfile _p;
    public LineFormatter(BrailleProfile profile) => _p = profile;

    private sealed class Unit
    {
        public StringBuilder Cells = new();
        public List<CellSpan> Spans = new();
        public List<int> Breaks = new();
    }

    public BrailleDocument Format(IReadOnlyList<BrailleToken> tokens)
    {
        var doc = new BrailleDocument { CellsPerLine = _p.CellsPerLine, LinesPerPage = _p.LinesPerPage };
        var lines = new List<BrailleLine>();
        BrailleLine line = NewLine(lines, paragraphStart: true);

        foreach (var (unit, isSpace, isNewline) in Units(tokens))
        {
            if (isNewline) { line = NewLine(lines, paragraphStart: true); continue; }
            if (isSpace)
            {
                if (IsLineEmpty(line)) continue;
                if (line.Length + unit.Cells.Length <= _p.CellsPerLine) Append(line, unit, 0, unit.Cells.Length);
                else line = NewLine(lines, false);
                continue;
            }
            int pos = 0;
            while (pos < unit.Cells.Length)
            {
                // A blank that separates a contraction from the previous word is not needed at line start.
                if (IsLineEmpty(line) && unit.Cells[pos] == BrailleCells.Blank) { pos++; continue; }
                int remaining = unit.Cells.Length - pos;
                int room = _p.CellsPerLine - line.Length;
                if (remaining <= room) { Append(line, unit, pos, remaining); break; }
                if (!IsLineEmpty(line) && remaining <= _p.CellsPerLine) { line = NewLine(lines, false); continue; }

                // Too long for the remaining room: split at the last syllable break that fits.
                int cont = _p.ContinuationCell?.Length ?? 0;
                int limit = pos + room - cont;
                int cut = unit.Breaks.Where(b => b > pos && b <= limit).DefaultIfEmpty(-1).Max();
                if (cut < 0)
                {
                    if (!IsLineEmpty(line)) { line = NewLine(lines, false); continue; }
                    cut = Math.Max(pos + 1, limit);
                    doc.HardSplits++;
                }
                else doc.LongWordSplits++;
                Append(line, unit, pos, cut - pos);
                if (cont > 0) line.Cells.Append(_p.ContinuationCell);
                pos = cut;
                line = NewLine(lines, false);
            }
        }

        // Drop trailing blank lines, then paginate.
        while (lines.Count > 0 && IsLineEmpty(lines[^1])) lines.RemoveAt(lines.Count - 1);
        for (int k = 0; k < lines.Count; k += _p.LinesPerPage)
        {
            var page = new BraillePage();
            page.Lines.AddRange(lines.Skip(k).Take(_p.LinesPerPage));
            doc.Pages.Add(page);
        }
        if (doc.Pages.Count == 0) doc.Pages.Add(new BraillePage());
        return doc;
    }

    private BrailleLine NewLine(List<BrailleLine> lines, bool paragraphStart)
    {
        // Reuse an empty last line instead of stacking blank lines.
        if (lines.Count > 0 && IsLineEmpty(lines[^1])) lines.RemoveAt(lines.Count - 1);
        var l = new BrailleLine();
        if (paragraphStart && _p.ParagraphIndent > 0) l.Cells.Append(BrailleCells.Blank, Math.Min(_p.ParagraphIndent, _p.CellsPerLine - 1));
        lines.Add(l);
        return l;
    }

    private static bool IsLineEmpty(BrailleLine l) => l.Spans.Count == 0;

    private static void Append(BrailleLine line, Unit u, int from, int len)
    {
        int offset = line.Length;
        line.Cells.Append(u.Cells.ToString(from, len));
        foreach (var s in u.Spans)
        {
            int a = Math.Max(s.CellStart, from), b = Math.Min(s.CellStart + s.CellLength, from + len);
            if (b > a || (s.CellLength == 0 && s.CellStart >= from && s.CellStart <= from + len))
                line.Spans.Add(s with { CellStart = offset + a - from, CellLength = Math.Max(0, b - a) });
        }
    }

    /// <summary>Groups tokens into unbreakable units: only spaces and clean Thai-word/Thai-word joins allow a break.</summary>
    private IEnumerable<(Unit Unit, bool IsSpace, bool IsNewline)> Units(IReadOnlyList<BrailleToken> tokens)
    {
        Unit? cur = null;
        BrailleToken? prev = null;
        foreach (var t in tokens)
        {
            var kind = t.Source.Kind;
            if (kind == SegmentKind.Newline)
            {
                if (cur is not null) { yield return (cur, false, false); cur = null; }
                yield return (new Unit(), false, true);
                prev = null; continue;
            }
            if (kind == SegmentKind.Space)
            {
                if (cur is not null) { yield return (cur, false, false); cur = null; }
                var u = new Unit(); u.Cells.Append(t.Cells);
                yield return (u, true, false);
                prev = t; continue;
            }
            bool breakable = cur is null ||
                (prev is not null && prev.Source.IsThaiWord && t.Source.IsThaiWord && !t.GlueToPrevious);
            if (breakable && cur is not null) { yield return (cur, false, false); cur = null; }
            cur ??= new Unit();
            int off = cur.Cells.Length;
            cur.Cells.Append(t.Cells);
            cur.Spans.Add(new CellSpan(off, t.Cells.Length, t.Source.Start, t.Source.Length, t.Source.Flags, t.Source.RuleId));
            foreach (var b in t.InnerBreaks) cur.Breaks.Add(off + b);
            if (off > 0) cur.Breaks.Add(off); // between glued tokens inside a too-long unit, as a last resort
            prev = t;
        }
        if (cur is not null) yield return (cur, false, false);
    }
}
