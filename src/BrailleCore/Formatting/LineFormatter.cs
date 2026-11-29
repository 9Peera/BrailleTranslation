using System.Text;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Formatting;

/// <summary>A print page reference: the print page labelled <c>Label</c> begins at normalized-text index <c>At</c>.</summary>
public sealed record PrintPageMark(int At, string Label);

/// <summary>Maps a run of cells on a line back to the source text (for routing keys and cursor sync).</summary>
public sealed record CellSpan(int CellStart, int CellLength, int SourceStart, int SourceLength, ReviewFlag Flags, long? RuleId);

public sealed class BrailleLine
{
    public StringBuilder Cells { get; } = new();
    /// <summary>Paragraph index in the source (0-based), -1 for layout lines (blank lines, page numbers).</summary>
    public int Paragraph { get; set; } = -1;
    /// <summary>Layout line kept even though it has no text (blank line before a heading, page number).</summary>
    public bool Fixed { get; set; }
    public bool IsPageNumber { get; set; }
    /// <summary>A print page change line (dots 3-6 and the print page number).</summary>
    public bool IsPrintPage { get; set; }
    /// <summary>The print page this line is on (null before the first [[หน้า n]] marker).</summary>
    public string? PrintPage { get; set; }
    public List<CellSpan> Spans { get; } = new();
    public int Length => Cells.Length;
    public override string ToString() => Cells.ToString();

    /// <summary>Source index for a cell (routing key), or -1.</summary>
    public int SourceAt(int cell) => Spans.FirstOrDefault(s => cell >= s.CellStart && cell < s.CellStart + s.CellLength)?.SourceStart ?? -1;
}

public sealed class BraillePage
{
    public List<BrailleLine> Lines { get; } = new();
    public int Number { get; set; }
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
        public string? PrintPage;
    }

    private string? _printLabel;
    private Func<string, string>? _printCells;

    private IReadOnlyList<ParagraphStyle> _styles = Array.Empty<ParagraphStyle>();
    private int _para;
    private ParagraphStyle Style(int p) => p < _styles.Count ? _styles[p] : ParagraphStyle.Body;

    /// <param name="styles">Style per source paragraph (line); missing entries are Body.</param>
    /// <param name="pageNumberCells">Renders a page number in braille (the engine uses the active table).</param>
    /// <param name="printMarks">Print page references, in text order.</param>
    /// <param name="printNumberCells">Renders a print page label in braille.</param>
    public BrailleDocument Format(IReadOnlyList<BrailleToken> tokens, IReadOnlyList<ParagraphStyle>? styles = null,
        Func<int, string>? pageNumberCells = null, IReadOnlyList<PrintPageMark>? printMarks = null,
        Func<string, string>? printNumberCells = null)
    {
        _styles = styles ?? Array.Empty<ParagraphStyle>();
        _para = 0;
        _printLabel = null;
        _printCells = printNumberCells ?? (l => l);
        var marks = _p.PrintPages == PrintPagePosition.None ? new List<PrintPageMark>() : (printMarks ?? Array.Empty<PrintPageMark>()).OrderBy(m => m.At).ToList();
        var doc = new BrailleDocument { CellsPerLine = _p.CellsPerLine, LinesPerPage = _p.LinesPerPage };
        var lines = new List<BrailleLine>();
        BrailleLine line = StartParagraph(lines);

        foreach (var (unit, isSpace, isNewline) in Units(tokens, marks))
        {
            if (unit.PrintPage is not null) { line = PrintPageChange(lines, line, unit.PrintPage); continue; }
            if (isNewline) { _para++; line = StartParagraph(lines); continue; }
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

        // Drop trailing blank lines (and a print page change with nothing after it), centre headings, then paginate.
        while (lines.Count > 0 && (IsLineEmpty(lines[^1]) || lines[^1].IsPrintPage)) lines.RemoveAt(lines.Count - 1);
        lines.RemoveAll(l => IsLineEmpty(l) && !l.Fixed);
        foreach (var l in lines.Where(l => l.Paragraph >= 0 && Style(l.Paragraph) != ParagraphStyle.Body)) Centre(l);
        Paginate(doc, lines, pageNumberCells, corner: marks.Count > 0 && _p.PrintPages is PrintPagePosition.TopCorner or PrintPagePosition.Both);
        return doc;
    }

    /// <summary>Starts print page <paramref name="label"/>: ends the current line, adds the change line (if wanted)
    /// and continues on a new line (indented again if the marker was at the start of a paragraph).</summary>
    private BrailleLine PrintPageChange(List<BrailleLine> lines, BrailleLine line, string label)
    {
        bool paraStart = IsLineEmpty(line) && line.Length > 0;
        if (IsLineEmpty(line)) lines.Remove(line);
        _printLabel = label;
        if (_p.PrintPages is PrintPagePosition.Line or PrintPagePosition.Both)
        {
            var number = _printCells!(label);
            var sep = new BrailleLine { Fixed = true, IsPrintPage = true, PrintPage = label };
            int dashes = _p.CellsPerLine - number.Length - 1;
            if (dashes > 0) sep.Cells.Append(BrailleCells.FromDots("36")[0], dashes).Append(BrailleCells.Blank);
            sep.Cells.Append(number.Length <= _p.CellsPerLine ? number : number[.._p.CellsPerLine]);
            lines.Add(sep);
        }
        var l = new BrailleLine { Paragraph = _para, PrintPage = label };
        if (paraStart && _p.ParagraphIndent > 0) l.Cells.Append(BrailleCells.Blank, Math.Min(_p.ParagraphIndent, _p.CellsPerLine - 1));
        lines.Add(l);
        return l;
    }

    private void Paginate(BrailleDocument doc, List<BrailleLine> lines, Func<int, string>? numberCells, bool corner)
    {
        bool numbered = _p.PageNumbers != PageNumberPosition.None && numberCells is not null && _p.LinesPerPage > 1;
        bool numTop = numbered && _p.PageNumbers is PageNumberPosition.TopRight or PageNumberPosition.TopLeft;
        bool top = numTop || (corner && _p.LinesPerPage > 2);
        bool bottom = numbered && _p.PageNumbers == PageNumberPosition.BottomRight;
        int body = Math.Max(1, _p.LinesPerPage - (top ? 1 : 0) - (bottom ? 1 : 0));
        int k = 0, n = 1;
        while (k < lines.Count || doc.Pages.Count == 0)
        {
            var page = new BraillePage { Number = n };
            // A blank layout line is pointless at the top of a page; so is a print page change line when the
            // corner already shows the print page.
            while (k < lines.Count && ((lines[k].Fixed && IsLineEmpty(lines[k])) || (corner && lines[k].IsPrintPage))) k++;
            var bodyLines = lines.Skip(k).Take(body).ToList();
            // A print page change line is never the last line of a braille page: it moves to the next page.
            if (bodyLines.Count > 1 && bodyLines[^1].IsPrintPage && k + bodyLines.Count < lines.Count) bodyLines.RemoveAt(bodyLines.Count - 1);
            k += bodyLines.Count;
            if (top)
            {
                // Braille page number at the top left or right; the print page number on the other side
                // (at the right when the braille page number is not at the top).
                var head = new BrailleLine { Fixed = true, IsPageNumber = numTop };
                string braille = numTop ? numberCells!(n) : "";
                string? label = corner ? bodyLines.FirstOrDefault()?.PrintPage : null;
                string print = label is null ? "" : _printCells!(label);
                bool brailleLeft = numTop && _p.PageNumbers == PageNumberPosition.TopLeft;
                string left = brailleLeft ? braille : (numTop ? print : "");
                string right = brailleLeft ? print : (numTop ? braille : print);
                if (left.Length + right.Length + (left.Length > 0 && right.Length > 0 ? 1 : 0) <= _p.CellsPerLine)
                {
                    head.Cells.Append(left);
                    if (right.Length > 0) head.Cells.Append(BrailleCells.Blank, _p.CellsPerLine - left.Length - right.Length).Append(right);
                }
                head.PrintPage = label;
                page.Lines.Add(head);
            }
            page.Lines.AddRange(bodyLines);
            if (bottom)
            {
                var num = new BrailleLine { Fixed = true, IsPageNumber = true };
                var cells = numberCells!(n);
                if (cells.Length < _p.CellsPerLine) num.Cells.Append(BrailleCells.Blank, _p.CellsPerLine - cells.Length).Append(cells);
                while (page.Lines.Count < _p.LinesPerPage - 1) page.Lines.Add(new BrailleLine { Fixed = true });
                page.Lines.Add(num);
            }
            doc.Pages.Add(page);
            n++;
            if (lines.Count == 0) break;
        }
    }

    /// <summary>Centres a heading line, shifting its routing spans.</summary>
    private void Centre(BrailleLine l)
    {
        var text = l.ToString().Trim(BrailleCells.Blank);
        int lead = l.ToString().Length - l.ToString().TrimStart(BrailleCells.Blank).Length;
        int pad = Math.Max(0, (_p.CellsPerLine - text.Length) / 2);
        var spans = l.Spans.Select(s => s with { CellStart = s.CellStart - lead + pad }).ToList();
        l.Cells.Clear(); l.Cells.Append(BrailleCells.Blank, pad).Append(text);
        l.Spans.Clear(); l.Spans.AddRange(spans);
    }

    private BrailleLine StartParagraph(List<BrailleLine> lines)
    {
        var style = Style(_para);
        if (style != ParagraphStyle.Body && lines.Any(l => !IsLineEmpty(l)))
        {
            if (lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed) lines.RemoveAt(lines.Count - 1);
            if (!(lines.Count > 0 && lines[^1].Fixed && IsLineEmpty(lines[^1]))) lines.Add(new BrailleLine { Fixed = true });
        }
        return NewLine(lines, paragraphStart: style == ParagraphStyle.Body);
    }

    private BrailleLine NewLine(List<BrailleLine> lines, bool paragraphStart)
    {
        // Reuse an empty last line instead of stacking blank lines (layout blank lines are kept).
        if (lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed) lines.RemoveAt(lines.Count - 1);
        var l = new BrailleLine { Paragraph = _para, PrintPage = _printLabel };
        if (paragraphStart && _p.ParagraphIndent > 0) l.Cells.Append(BrailleCells.Blank, Math.Min(_p.ParagraphIndent, _p.CellsPerLine - 1));
        lines.Add(l);
        return l;
    }

    private static bool IsLineEmpty(BrailleLine l) => l.Spans.Count == 0 && !l.IsPrintPage;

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
    private IEnumerable<(Unit Unit, bool IsSpace, bool IsNewline)> Units(IReadOnlyList<BrailleToken> tokens, List<PrintPageMark> marks)
    {
        Unit? cur = null;
        BrailleToken? prev = null;
        int mi = 0;
        foreach (var t in tokens)
        {
            if (mi < marks.Count && marks[mi].At <= t.Source.Start)
            {
                if (cur is not null) { yield return (cur, false, false); cur = null; }
                while (mi < marks.Count && marks[mi].At <= t.Source.Start) yield return (new Unit { PrintPage = marks[mi++].Label }, false, false);
                prev = null;
            }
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
        while (mi < marks.Count) yield return (new Unit { PrintPage = marks[mi++].Label }, false, false);
    }
}
