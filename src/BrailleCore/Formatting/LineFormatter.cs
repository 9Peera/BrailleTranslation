using System.Text;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Formatting;

/// <summary>A print page reference: the print page labelled <c>Label</c> begins at normalized-text index <c>At</c>.
/// <c>Header</c>: a running head marker instead ([[หัวกระดาษ …]]); an empty label removes the running head.</summary>
public sealed record PrintPageMark(int At, string Label, bool Header = false)
{
    /// <summary>A tactile graphic ([[ภาพนูน …]]): its caption lines, then its rows of braille cells.</summary>
    public IReadOnlyList<string>? Graphic { get; init; }
    /// <summary>A graphic that starts on a new braille page (the engine puts a page break before it).</summary>
    public bool BreakBefore { get; init; }
    /// <summary>How many of <see cref="Graphic"/>'s lines are the caption.</summary>
    public int CaptionLines { get; init; }
    /// <summary>[[หน้าใหม่]] / [[เล่มใหม่]]: the text after it starts a new braille page / volume.</summary>
    public BreakKind Break { get; init; }
    /// <summary>The <see cref="Graphic"/> lines are a table (kept on one page when it fits, not a picture).</summary>
    public bool IsTable { get; init; }
    /// <summary>A footnote referred to here: its text (braille lines from <see cref="NoteLines"/>).</summary>
    public string? Note { get; init; }
}

public enum BreakKind { None, Page, Volume }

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
    /// <summary>The running head in force on this line (null = none).</summary>
    public string? Header { get; set; }
    /// <summary>Running head line at the top of a page.</summary>
    public bool IsHeader { get; set; }
    /// <summary>A line of a tactile graphic or its caption; lines of one graphic share a group number (kept on one page).</summary>
    public int GraphicGroup { get; set; }
    public bool IsGraphic => GraphicGroup > 0;
    /// <summary>A line of a table (its lines also share a <see cref="GraphicGroup"/>).</summary>
    public bool IsTable { get; set; }
    /// <summary>A line of a footnote.</summary>
    public bool IsNote { get; set; }
    /// <summary>The line starts a new braille page ([[หน้าใหม่]]) or a new volume ([[เล่มใหม่]]).</summary>
    public BreakKind BreakBefore { get; set; }
    /// <summary>A word was cut where it has no syllable break (to check before printing).</summary>
    public bool HardSplit { get; set; }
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
    /// <summary>Volume (1, 2 …) of a book.</summary>
    public int Volume { get; set; } = 1;
    /// <summary>A preliminary page (cover, contents, notes), numbered "ก1", "ก2"…</summary>
    public bool Prelim { get; set; }
    /// <summary>The page number as shown ("12", "ก2"; "" for a cover).</summary>
    public string Label { get; set; } = "";
    internal int StartLine { get; set; }
}

/// <summary>A volume of a book: its pages in <see cref="BrailleDocument.Pages"/> and the numbers it covers.</summary>
public sealed record VolumeInfo(int Number, int FirstPage, int PageCount, int FirstBraille, int LastBraille, string? FirstPrint, string? LastPrint);

public sealed class BrailleDocument
{
    public List<BraillePage> Pages { get; } = new();
    public int CellsPerLine { get; init; }
    public int LinesPerPage { get; init; }
    public int LongWordSplits { get; set; }
    public int HardSplits { get; set; }

    public IEnumerable<BrailleLine> AllLines => Pages.SelectMany(p => p.Lines);

    /// <summary>Volumes (one when the text is not split).</summary>
    public List<VolumeInfo> Volumes { get; } = new();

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
public sealed partial class LineFormatter
{
    private readonly BrailleProfile _p;
    public LineFormatter(BrailleProfile profile) => _p = profile;

    private sealed class Unit
    {
        public StringBuilder Cells = new();
        public List<CellSpan> Spans = new();
        public List<int> Breaks = new();
        public string? PrintPage;
        public bool HeaderMark;
        public PrintPageMark? Graphic;
        public BreakKind Break;
        public string? Note;
    }

    private string? _printLabel;
    private string? _header;
    private int _runover;
    private Func<string, int, List<string>>? _headerLines;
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
        Func<string, string>? printNumberCells = null, Func<string, int, List<string>>? headerLines = null)
    {
        _styles = styles ?? Array.Empty<ParagraphStyle>();
        _para = 0;
        _printLabel = null;
        _header = string.IsNullOrWhiteSpace(_p.RunningHead) ? null : _p.RunningHead!.Trim();
        _headerLines = headerLines;
        _runover = 0;
        _printCells = printNumberCells ?? (l => l);
        _graphics = 0;
        _numberCells = pageNumberCells;
        var marks = (printMarks ?? Array.Empty<PrintPageMark>())
            .Where(m => m.Header || m.Graphic is not null || m.Break != BreakKind.None || m.Note is not null || _p.PrintPages != PrintPagePosition.None).OrderBy(m => m.At).ToList();
        bool printMarksUsed = marks.Any(m => !m.Header && m.Graphic is null && m.Break == BreakKind.None && m.Note is null);
        _notes.Clear(); _noteNumber = 0; _allNotes.Clear();
        var doc = new BrailleDocument { CellsPerLine = _p.CellsPerLine, LinesPerPage = _p.LinesPerPage };
        var lines = new List<BrailleLine>();
        BrailleLine line = StartParagraph(lines);

        foreach (var (unit, isSpace, isNewline) in Units(tokens, marks))
        {
            if (unit.Graphic is not null) { line = InsertGraphic(lines, line, unit.Graphic); continue; }
            if (unit.Break != BreakKind.None) { line = BreakLine(lines, line, unit.Break); continue; }
            if (unit.Note is not null) { line = NoteRef(lines, line, unit.Note); continue; }
            if (unit.PrintPage is not null)
            {
                if (unit.HeaderMark) { _header = unit.PrintPage.Length == 0 ? null : unit.PrintPage; if (IsLineEmpty(line)) line.Header = _header; }
                else line = PrintPageChange(lines, line, unit.PrintPage);
                continue;
            }
            if (isNewline)
            {
                _para++;
                // notes go after the paragraph (or before the next chapter)
                if (_notes.Count > 0 && (_p.Notes == NotePlacement.Paragraph
                    || (_p.Notes == NotePlacement.Chapter && Style(_para) == ParagraphStyle.Heading1)))
                    FlushNotes(lines);
                line = StartParagraph(lines);
                continue;
            }
            if (isSpace)
            {
                if (IsLineEmpty(line)) continue;
                if (line.Length + unit.Cells.Length <= _p.CellsPerLine) Append(line, unit, 0, unit.Cells.Length);
                else line = NewLine(lines, _runover);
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
                if (!IsLineEmpty(line) && remaining <= _p.CellsPerLine) { line = NewLine(lines, _runover); continue; }

                // Too long for the remaining room: split at the last syllable break that fits.
                int cont = _p.ContinuationCell?.Length ?? 0;
                int limit = pos + room - cont;
                int cut = unit.Breaks.Where(b => b > pos && b <= limit).DefaultIfEmpty(-1).Max();
                if (cut < 0)
                {
                    if (!IsLineEmpty(line)) { line = NewLine(lines, _runover); continue; }
                    cut = Math.Max(pos + 1, limit);
                    doc.HardSplits++;
                    line.HardSplit = true;
                }
                else doc.LongWordSplits++;
                Append(line, unit, pos, cut - pos);
                if (cont > 0) line.Cells.Append(_p.ContinuationCell);
                pos = cut;
                line = NewLine(lines, _runover);
            }
        }

        if (_notes.Count > 0 && _p.Notes != NotePlacement.End) FlushNotes(lines);
        if (_allNotes.Count > 0 && _p.Notes == NotePlacement.End)
        {
            var title = Text("เชิงอรรถ", _p.CellsPerLine - 2);
            lines.Add(new BrailleLine { Fixed = true });
            foreach (var c in title)
            {
                var l = new BrailleLine { Fixed = true, IsNote = true };
                l.Cells.Append(BrailleCells.Blank, Math.Max(0, (_p.CellsPerLine - c.Length) / 2)).Append(c);
                lines.Add(l);
            }
            foreach (var (n, text) in _allNotes) AddNote(lines, n, text);
        }
        // Drop trailing blank lines (and a print page change with nothing after it), centre headings, then paginate.
        while (lines.Count > 0 && (IsLineEmpty(lines[^1]) || lines[^1].IsPrintPage)) lines.RemoveAt(lines.Count - 1);
        // a page / volume break on a line that stays empty moves to the next line with text
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].BreakBefore != BreakKind.None && IsLineEmpty(lines[i]) && !lines[i].Fixed)
            {
                int j = i + 1;
                while (j < lines.Count && IsLineEmpty(lines[j])) j++;
                if (j < lines.Count && lines[j].BreakBefore < lines[i].BreakBefore) lines[j].BreakBefore = lines[i].BreakBefore;
            }
        lines.RemoveAll(l => IsLineEmpty(l) && !l.Fixed);
        foreach (var l in lines.Where(l => l.Paragraph >= 0 && Style(l.Paragraph) == ParagraphStyle.Heading1)) Centre(l);
        bool corner = printMarksUsed && _p.PrintPages is PrintPagePosition.TopCorner or PrintPagePosition.Both;
        if (_p.Book.Enabled || lines.Any(l => l.BreakBefore == BreakKind.Volume)) Book(doc, lines, pageNumberCells, corner);
        else
        {
            doc.Pages.AddRange(Paginate(lines, pageNumberCells, corner, 1));
            AddVolume(doc, 1, 0);
        }
        return doc;
    }

    // ------------------------------------------------------------------ footnotes

    private readonly List<(int Number, string Text)> _notes = new(), _allNotes = new();
    private int _noteNumber;

    /// <summary>The reference "(1)" at the place of the note; the note waits for its place (or goes in the text).</summary>
    private BrailleLine NoteRef(List<BrailleLine> lines, BrailleLine line, string text)
    {
        int n = ++_noteNumber;
        int W = _p.CellsPerLine;
        if (_p.Notes == NotePlacement.Inline)
        {
            // the note in the text, in parentheses, wrapped like the text (Thai has no blanks between words)
            var rows = Text($"(เชิงอรรถ {n}: {text.Trim()})", Math.Max(4, W - _runover));
            for (int i = 0; i < rows.Count; i++)
            {
                bool sameLine = i == 0 && !IsLineEmpty(line) && line.Length + 1 + rows[i].Length <= W;
                // lines holding note cells are not empty (they carry no source spans)
                if (i == 0 && IsLineEmpty(line) && line.Length + rows[i].Length <= W) { line.Cells.Append(rows[i]); line.IsNote = true; continue; }
                if (sameLine) { line.Cells.Append(BrailleCells.Blank).Append(rows[i]); line.IsNote = true; continue; }
                line = NewLine(lines, _runover);
                line.Cells.Append(rows[i]);
                line.IsNote = true;
            }
            return line;
        }
        if (_p.Notes == NotePlacement.End) _allNotes.Add((n, text)); else _notes.Add((n, text));
        var cells = _printCells!($"({n})");
        if (line.Length + cells.Length > W && !IsLineEmpty(line)) line = NewLine(lines, _runover);
        line.Cells.Append(cells.Length <= W ? cells : cells[..W]);
        line.IsNote = true;
        return line;
    }

    private void FlushNotes(List<BrailleLine> lines)
    {
        // after the last line with text (a new empty paragraph line may already be there)
        foreach (var (n, text) in _notes) AddNote(lines, n, text);
        _notes.Clear();
    }

    /// <summary>A note: "(n) text", first line from cell 5, runover from cell 3 (set apart from paragraphs at 3/1).</summary>
    private void AddNote(List<BrailleLine> lines, int n, string text)
    {
        if (lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed) lines.RemoveAt(lines.Count - 1);
        var cells = string.Join(BrailleCells.Blank.ToString(), Text($"({n}) {text.Trim()}", 10_000));
        foreach (var row in Tables.Wrap(cells, _p.CellsPerLine, 4, 2))
        {
            var l = new BrailleLine { Fixed = true, IsNote = true, PrintPage = _printLabel, Header = _header, Paragraph = -1 };
            l.Cells.Append(row);
            lines.Add(l);
        }
    }

    /// <summary>[[หน้าใหม่]] / [[เล่มใหม่]]: the text goes on in a new line that starts a new page / volume.</summary>
    private BrailleLine BreakLine(List<BrailleLine> lines, BrailleLine line, BreakKind kind)
    {
        int keepIndent = IsLineEmpty(line) ? line.Length : _runover;
        if (IsLineEmpty(line)) lines.Remove(line);
        var next = new BrailleLine { Paragraph = _para, PrintPage = _printLabel, Header = _header, BreakBefore = kind };
        if (keepIndent > 0) next.Cells.Append(BrailleCells.Blank, Math.Min(keepIndent, _p.CellsPerLine - 1));
        lines.Add(next);
        return next;
    }

    private int _graphics;
    private Func<int, string>? _numberCells;

    /// <summary>A tactile graphic on lines of its own (caption first), then the text goes on in a new line.</summary>
    private BrailleLine InsertGraphic(List<BrailleLine> lines, BrailleLine line, PrintPageMark g)
    {
        int keepIndent = IsLineEmpty(line) ? line.Length : _runover;
        var carried = BreakKind.None;   // a page or volume break just before the graphic: its first line starts the page
        if (IsLineEmpty(line)) { carried = line.BreakBefore; lines.Remove(line); }
        int group = ++_graphics;
        for (int i = 0; i < g.Graphic!.Count; i++)
        {
            var l = new BrailleLine { Fixed = true, GraphicGroup = group, IsTable = g.IsTable, PrintPage = _printLabel, Header = _header, Paragraph = _para,
                BreakBefore = i == 0 ? carried : BreakKind.None };
            var row = g.Graphic[i];
            if (i < g.CaptionLines) l.Cells.Append(row);
            else l.Cells.Append(row.Length > _p.CellsPerLine ? row[.._p.CellsPerLine] : row);
            lines.Add(l);
        }
        var next = new BrailleLine { Paragraph = _para, PrintPage = _printLabel, Header = _header };
        if (keepIndent > 0) next.Cells.Append(BrailleCells.Blank, Math.Min(keepIndent, _p.CellsPerLine - 1));
        lines.Add(next);
        return next;
    }

    /// <summary>Starts print page <paramref name="label"/>: ends the current line, adds the change line (if wanted)
    /// and continues on a new line (indented again if the marker was at the start of a paragraph).</summary>
    private BrailleLine PrintPageChange(List<BrailleLine> lines, BrailleLine line, string label)
    {
        int keepIndent = IsLineEmpty(line) ? line.Length : _runover;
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
        var l = new BrailleLine { Paragraph = _para, PrintPage = label, Header = _header };
        if (keepIndent > 0) l.Cells.Append(BrailleCells.Blank, Math.Min(keepIndent, _p.CellsPerLine - 1));
        lines.Add(l);
        return l;
    }

    /// <summary>Pages for <paramref name="lines"/>, numbered from <paramref name="first"/>.</summary>
    private List<BraillePage> Paginate(List<BrailleLine> lines, Func<int, string>? numberCells, bool corner, int firstNumber)
    {
        var pages = new List<BraillePage>();
        int W = _p.CellsPerLine;
        bool numbered = _p.PageNumbers != PageNumberPosition.None && numberCells is not null && _p.LinesPerPage > 1;
        bool numTop = numbered && _p.PageNumbers is PageNumberPosition.TopRight or PageNumberPosition.TopLeft;
        bool bottom = numbered && _p.PageNumbers == PageNumberPosition.BottomRight;
        bool anyHeader = _headerLines is not null && (!string.IsNullOrEmpty(_p.RunningHead) || lines.Any(l => l.Header is not null));
        int k = 0, n = firstNumber;
        while (k < lines.Count || pages.Count == 0)
        {
            var page = new BraillePage { Number = n, Label = n.ToString(System.Globalization.CultureInfo.InvariantCulture), StartLine = k };
            // A blank layout line is pointless at the top of a page; so is a print page change line when the
            // corner already shows the print page.
            while (k < lines.Count && ((lines[k].Fixed && IsLineEmpty(lines[k])) || (corner && lines[k].IsPrintPage))) k++;
            var firstLine = k < lines.Count ? lines[k] : null;

            // ---- top of the page: braille page number, running head (centred, wrapping), print page number
            string braille = numTop ? numberCells!(n) : "";
            string? label = corner ? firstLine?.PrintPage : null;
            string print = label is null ? "" : _printCells!(label);
            bool brailleLeft = numTop && _p.PageNumbers == PageNumberPosition.TopLeft;
            string left = brailleLeft ? braille : (numTop ? print : "");
            string right = brailleLeft ? print : (numTop ? braille : print);
            string? headText = anyHeader && (n > firstNumber || firstNumber > 1 || _p.RunningHeadFirstPage) ? (firstLine?.Header ?? (k >= lines.Count ? null : _header)) : null;
            if (firstLine is null && n == firstNumber) headText = _p.RunningHeadFirstPage ? _p.RunningHead : null;
            var head = new List<BrailleLine>();
            bool top = numTop || (corner && _p.LinesPerPage > 2) || headText is not null;
            if (top)
            {
                var first = new BrailleLine { Fixed = true, IsPageNumber = numTop, PrintPage = label };
                // The running head is centred on the page; on the number line it must keep two cells from each number.
                int side = Math.Max(left.Length, right.Length);
                int middle = side == 0 ? W : W - 2 * (side + 2);
                var hl = headText is null ? new List<string>() : _headerLines!(headText, Math.Max(4, middle));
                // Further lines of a long running head: same centre, same width as the first.
                var rest = hl.Count > 1 && middle >= 4 ? hl.Skip(1).ToList() : new List<string>();
                var row = new StringBuilder(new string(BrailleCells.Blank, W));
                if (hl.Count > 0 && middle >= 4) Place(row, hl[0], (W - hl[0].Length) / 2);
                Place(row, left, 0);
                if (right.Length > 0) Place(row, right, W - right.Length);
                first.Cells.Append(row.ToString().TrimEnd(BrailleCells.Blank));
                first.IsHeader = hl.Count > 0;
                head.Add(first);
                foreach (var r in rest)
                {
                    var hlLine = new BrailleLine { Fixed = true, IsHeader = true };
                    hlLine.Cells.Append(BrailleCells.Blank, Math.Max(0, (W - r.Length) / 2)).Append(r);
                    head.Add(hlLine);
                }
            }
            int body = Math.Max(1, _p.LinesPerPage - head.Count - (bottom ? 1 : 0));

            var bodyLines = lines.Skip(k).Take(body).ToList();
            // [[หน้าใหม่]] / [[เล่มใหม่]]: the page ends before the line that breaks
            int brk = bodyLines.FindIndex(1, l => l.BreakBefore != BreakKind.None);
            if (brk > 0) bodyLines = bodyLines.Take(brk).ToList();
            bool more = k + bodyLines.Count < lines.Count;
            // A print page change line is never the last line of a braille page: it moves to the next page.
            if (more && bodyLines.Count > 1 && bodyLines[^1].IsPrintPage) bodyLines.RemoveAt(bodyLines.Count - 1);
            // A heading is never left at the foot of a page: it goes over with the text after it.
            if (more)
            {
                int cut = bodyLines.Count;
                while (cut > 1 && (IsHeadingLine(bodyLines[cut - 1]) || (bodyLines[cut - 1].Fixed && IsLineEmpty(bodyLines[cut - 1]))))
                    cut--;
                if (cut < bodyLines.Count && cut >= 1 && bodyLines.Take(cut).Any(l => !IsLineEmpty(l)))
                    bodyLines = bodyLines.Take(cut).ToList();
            }
            // A tactile graphic stays on one page when it fits on a page; else it goes on to the next.
            if (more && bodyLines.Count > 0 && bodyLines[^1].IsGraphic && k + bodyLines.Count < lines.Count
                && lines[k + bodyLines.Count].GraphicGroup == bodyLines[^1].GraphicGroup)
            {
                int grp = bodyLines[^1].GraphicGroup;
                int start = bodyLines.FindIndex(l => l.GraphicGroup == grp);
                if (start > 0 && lines.Count(l => l.GraphicGroup == grp) <= body) bodyLines = bodyLines.Take(start).ToList();
            }
            k += bodyLines.Count;
            page.Lines.AddRange(head);
            page.Lines.AddRange(bodyLines);
            if (bottom)
            {
                var num = new BrailleLine { Fixed = true, IsPageNumber = true };
                var cells = numberCells!(n);
                if (cells.Length < W) num.Cells.Append(BrailleCells.Blank, W - cells.Length).Append(cells);
                while (page.Lines.Count < _p.LinesPerPage - 1) page.Lines.Add(new BrailleLine { Fixed = true });
                page.Lines.Add(num);
            }
            pages.Add(page);
            n++;
            if (lines.Count == 0) break;
        }
        return pages;
    }

    private bool IsHeadingLine(BrailleLine l) => l.Paragraph >= 0 && !IsLineEmpty(l) && IsHeading(Style(l.Paragraph));

    private static void Place(StringBuilder row, string cells, int at)
    {
        for (int i = 0; i < cells.Length && at + i < row.Length; i++) if (at + i >= 0) row[at + i] = cells[i];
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
        // A blank line before a heading (never between paragraphs).
        var carried = lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed ? lines[^1].BreakBefore : BreakKind.None;
        if (IsHeading(style) && lines.Any(l => !IsLineEmpty(l)) && carried == BreakKind.None)
        {
            if (lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed) lines.RemoveAt(lines.Count - 1);
            if (!(lines.Count > 0 && lines[^1].Fixed && IsLineEmpty(lines[^1]))) lines.Add(new BrailleLine { Fixed = true, Header = _header });
        }
        // First-line and runover positions (cells counted from the start of the text area):
        // paragraph 3/1, heading 2 at 5/5, heading 3 at 1, block 1/1, list level n at 1+2(n−1) / 3+2(n−1).
        int indent = Math.Max(0, _p.ParagraphIndent);
        var (first, runover) = style switch
        {
            ParagraphStyle.Body => (indent, 0),
            ParagraphStyle.Heading2 => (4, 4),
            ParagraphStyle.List1 => (0, 2),
            ParagraphStyle.List2 => (2, 4),
            ParagraphStyle.List3 => (4, 6),
            _ => (0, 0),
        };
        _runover = Math.Min(runover, Math.Max(0, _p.CellsPerLine / 3));
        return NewLine(lines, Math.Min(first, Math.Max(0, _p.CellsPerLine / 3)));
    }

    private static bool IsHeading(ParagraphStyle s) => s is ParagraphStyle.Heading1 or ParagraphStyle.Heading2 or ParagraphStyle.Heading3;

    private BrailleLine NewLine(List<BrailleLine> lines, int indent)
    {
        // Reuse an empty last line instead of stacking blank lines (layout blank lines are kept); a page or volume
        // break it carries goes on to the new line.
        var carry = BreakKind.None;
        if (lines.Count > 0 && IsLineEmpty(lines[^1]) && !lines[^1].Fixed) { carry = lines[^1].BreakBefore; lines.RemoveAt(lines.Count - 1); }
        var l = new BrailleLine { Paragraph = _para, PrintPage = _printLabel, Header = _header, BreakBefore = carry };
        if (indent > 0) l.Cells.Append(BrailleCells.Blank, Math.Min(indent, _p.CellsPerLine - 1));
        lines.Add(l);
        return l;
    }

    private static bool IsLineEmpty(BrailleLine l) => l.Spans.Count == 0 && !l.IsPrintPage && !l.IsGraphic && !l.IsNote;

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
                while (mi < marks.Count && marks[mi].At <= t.Source.Start) { var m = marks[mi++]; yield return (MarkUnit(m), false, false); }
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
        while (mi < marks.Count) { var m = marks[mi++]; yield return (MarkUnit(m), false, false); }
    }

    private static Unit MarkUnit(PrintPageMark m) =>
        m.Note is not null ? new Unit { Note = m.Note }
        : m.Break != BreakKind.None ? new Unit { Break = m.Break }
        : m.Graphic is not null ? new Unit { Graphic = m } : new Unit { PrintPage = m.Label, HeaderMark = m.Header };
}
