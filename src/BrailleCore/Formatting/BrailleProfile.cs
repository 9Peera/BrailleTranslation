namespace ThaiBraille.Core.Formatting;

public enum PageNumberPosition { None, BottomRight, TopRight, TopLeft }

/// <summary>
/// Where print page references (หน้าอ้างอิงตาดี, from [[หน้า n]] markers) appear:
/// Line = a line of dots 3-6 ending with the print page number where the print page begins;
/// TopCorner = the print page on which each braille page begins, in the top line (at the right, or at the left
/// when the braille page number is already at the top right); Both = the two together (the line is left out when
/// the print page begins at the top of a braille page, since the corner already shows it).
/// </summary>
public enum PrintPagePosition { None, Line, TopCorner, Both }

/// <summary>A paper type: page size (mm), cells × lines that fit, default margins (lines top/bottom, cells left/right).</summary>
public sealed record PaperType(string Id, double W, double H, int Cells, int Lines, bool Booklet = false)
{
    public bool Landscape => W > H;
    /// <summary>Default margins: a text area centred with about half an inch (12.7 mm) on every side — 10 mm on the
    /// small pages of a booklet, with one cell more on the binding side.</summary>
    public (int Top, int Bottom, int Left, int Right) Margins => NiceMargins(W, H, Cells, Lines, Booklet);
    public int Top => Margins.Top;
    public int Bottom => Margins.Bottom;
    public int Left => Margins.Left;
    public int Right => Margins.Right;
    public int TextCells => Cells - Left - Right;
    public int TextLines => Lines - Top - Bottom;

    public static (int Top, int Bottom, int Left, int Right) NiceMargins(double w, double h, int cells, int lines, bool booklet)
    {
        double side = booklet ? 10 : 12.7;
        int tc = Math.Max(1, Math.Min(cells, (int)Math.Floor((w - 2 * side) / 6.2) - (booklet ? 1 : 0)));
        int tl = Math.Max(1, Math.Min(lines, (int)Math.Floor((h - 2 * side) / 10.0)));
        int ex = cells - tc, ey = lines - tl;
        int left = (ex + 1) / 2, right = ex - left;
        if (booklet && right > 0) { left++; right--; }
        int top = (ey + 1) / 2;
        return (top, ey - top, left, right);
    }
}

/// <summary>Paragraph style. Headings are centred with a blank line before them (convention to be confirmed).</summary>
/// <summary>
/// Body: first line at cell 3 (indent), runovers at cell 1. Heading1: centred. Heading2: cell 5. Heading3: cell 1.
/// Block: not a paragraph, every line at cell 1. ListN: first line at cell 1 + 2(N−1), runovers two cells further in.
/// </summary>
public enum ParagraphStyle { Body, Heading1, Heading2, Heading3, Block, List1, List2, List3 }

/// <summary>Job profile: table + paper + layout choices (design doc sections 5–6). Defaults are provisional.</summary>
public sealed record BrailleProfile
{
    /// <summary>Main liblouis table file: th-g0.utb (uncontracted), th-g1.utb (partial), th-g2.ctb (full contraction).</summary>
    public string Table { get; init; } = "th-g1.utb";

    /// <summary>Thai table used for Thai text when the main table is another language (TableCatalog.ThaiWith).</summary>
    public string ThaiTable { get; init; } = "th-g1.utb";

    /// <summary>Table for text in another script found in the document: script (lao, khmer, myanmar, han, kana,
    /// hangul) → table file. Scripts not listed use <see cref="TableCatalog.DefaultFor"/>.</summary>
    public IReadOnlyDictionary<string, string> LanguageTables { get; init; } = new Dictionary<string, string>();
    public int CellsPerLine { get; init; } = 40;
    public int LinesPerPage { get; init; } = 25;
    /// <summary>Blank cells at the start of each paragraph (Thai convention still to be confirmed).</summary>
    public int ParagraphIndent { get; init; } = 2;
    /// <summary>
    /// Open question in the design doc: write Thai words joined as in print (false, default)
    /// or separate them with a blank cell (true). Word boundaries are used for line breaks either way.
    /// </summary>
    public bool SpaceBetweenThaiWords { get; init; }
    /// <summary>Optional cell appended when a long word has to be split across lines (null = none).</summary>
    public string? ContinuationCell { get; init; }
    /// <summary>Add dots 7–8 under words that need review (preview/display only, never printed).</summary>
    public bool ReviewMarks { get; init; }

    /// <summary>Braille page number, right-aligned on its own line (reserves one line per page).</summary>
    public PageNumberPosition PageNumbers { get; init; } = PageNumberPosition.None;
    /// <summary>Print page references from [[หน้า n]] markers in the text.</summary>
    public PrintPagePosition PrintPages { get; init; } = PrintPagePosition.TopCorner;

    /// <summary>Margins inside <see cref="CellsPerLine"/> × <see cref="LinesPerPage"/>: blank lines at the top,
    /// lines kept free at the bottom, blank cells at the start of each line, cells kept free at the end.</summary>
    public int MarginTop { get; init; }
    public int MarginBottom { get; init; }
    public int MarginLeft { get; init; }
    public int MarginRight { get; init; }

    /// <summary>
    /// "As you see" (ตามที่เห็น): the pages are the text area only — line 1, cell 1 at the top left, every page
    /// filled with blank lines to its full length — and the margins are added when embossing (from the page and
    /// embosser settings), not in the pages or the BRF/PEF files. Off: the margins are part of every page (as before).
    /// </summary>
    public bool MarginsAtPrint { get; init; }

    /// <summary>Automatic formatting before translation (see <see cref="AutoFormatter"/>).</summary>
    public FormatMode Format { get; init; } = FormatMode.Auto;
    /// <summary>The rules used in <see cref="FormatMode.Custom"/>.</summary>
    public FormatRules FormatRules { get; init; } = FormatRules.All;
    /// <summary>Corrections of the automatic layout for this document.</summary>
    public IReadOnlyList<FormatOverride> FormatOverrides { get; init; } = Array.Empty<FormatOverride>();
    /// <summary>Running head (หัวกระดาษ) on the top line of each page, centred; [[หัวกระดาษ …]] markers change it.</summary>
    public string? RunningHead { get; init; }
    /// <summary>Show the running head on the first page too (usually left off the title page).</summary>
    public bool RunningHeadFirstPage { get; init; }

    /// <summary>Treat lines starting with # / ## / ### as headings (Markdown, Notepad++).</summary>
    public bool MarkdownHeadings { get; init; }

    public string Name { get; init; } = "default";

    /// <summary>Tables: columns when they fit (Auto), always columns, or listed rows.</summary>
    public TableStyle Tables { get; init; } = TableStyle.Auto;
    /// <summary>Where footnotes go: after the paragraph with the reference, at the end of the chapter, at the end, or inline.</summary>
    public NotePlacement Notes { get; init; } = NotePlacement.Paragraph;

    /// <summary>Book production: cover page, contents, volumes (หนังสือ). Off by default.</summary>
    public BookOptions Book { get; init; } = new();

    /// <summary>Computes cells/lines from paper size (mm), margins (mm) and cell/line pitch (mm).</summary>
    public static (int Cells, int Lines) FitPaper(double widthMm, double heightMm, double marginMm = 12.7,
        double cellPitchMm = 6.2, double linePitchMm = 10.0) =>
        ((int)Math.Floor((widthMm - 2 * marginMm) / cellPitchMm), (int)Math.Floor((heightMm - 2 * marginMm) / linePitchMm));

    /// <summary>
    /// Paper types: page size in mm (for a booklet, one page = half of the landscape sheet, folded), how many cells
    /// and lines fit (6.2 mm cells, 10 mm lines), and margins that centre a well-proportioned text area.
    /// The same table is in WordAddin/Logic/Embossers.cs (FilePapers) and the NVDA add-on (logic.PAPERS); a test keeps them equal.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, PaperType> Papers = new[]
    {
        new PaperType("a4", 210, 297, 32, 28),
        new PaperType("a4-landscape", 297, 210, 46, 19),
        new PaperType("a3", 297, 420, 46, 41),
        new PaperType("a3-landscape", 420, 297, 66, 28),
        new PaperType("letter", 215.9, 279.4, 33, 26),
        new PaperType("letter-landscape", 279.4, 215.9, 43, 20),
        new PaperType("braille-11x11.5", 279.4, 292.1, 43, 27),
        new PaperType("braille-11.5x11", 292.1, 279.4, 45, 26),
        new PaperType("tractor-11x8.5", 279.4, 215.9, 43, 20),
        new PaperType("a4-booklet", 148.5, 210, 23, 19, Booklet: true),
        new PaperType("a3-booklet", 210, 297, 33, 29, Booklet: true),
        new PaperType("letter-booklet", 139.7, 215.9, 21, 19, Booklet: true),
        new PaperType("tabloid-booklet", 215.9, 279.4, 33, 26, Booklet: true),
        new PaperType("braille-booklet", 146, 279.4, 22, 26, Booklet: true),
    }.ToDictionary(p => p.Id);
}

/// <summary>
/// A braille book: each volume starts with its cover page (title, author, "เล่ม 2 จาก 5", braille and print page
/// ranges, who produced it) and its contents; volumes split at chapters near <see cref="VolumePages"/>.
/// Preliminary pages are numbered apart (ก1, ก2…), so the text keeps its own page numbers.
/// </summary>
public sealed record BookOptions
{
    public bool Cover { get; init; }
    public bool Contents { get; init; }
    /// <summary>Heading levels in the contents (1–3).</summary>
    public int ContentsLevels { get; init; } = 2;
    /// <summary>Braille pages of text per volume (0 = one volume unless [[เล่มใหม่]] is used).</summary>
    public int VolumePages { get; init; }
    /// <summary>Each volume's text starts at page 1 (else the numbers run on through the volumes).</summary>
    public bool RestartNumbers { get; init; }
    /// <summary>Prefix of preliminary page numbers (cover, contents, notes).</summary>
    public string PrelimPrefix { get; init; } = "ก";
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? Producer { get; init; }
    public string? Transcriber { get; init; }
    public string? Proofreader { get; init; }
    public string? Year { get; init; }
    /// <summary>Transcriber's notes (หมายเหตุผู้ถอด): a page after the cover of the first volume.</summary>
    public string? Note { get; init; }

    public bool Enabled => Cover || Contents || VolumePages > 0 || !string.IsNullOrWhiteSpace(Note);
}

/// <summary>Where footnotes (เชิงอรรถ) are placed in braille.</summary>
public enum NotePlacement
{
    /// <summary>After the paragraph that refers to them (default).</summary>
    Paragraph,
    /// <summary>At the end of the chapter (before the next main heading).</summary>
    Chapter,
    /// <summary>All together at the end, under the heading "เชิงอรรถ".</summary>
    End,
    /// <summary>In the text, in parentheses, where the reference is.</summary>
    Inline,
}
