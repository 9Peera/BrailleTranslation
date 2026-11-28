namespace ThaiBraille.Core.Formatting;

public enum PageNumberPosition { None, BottomRight, TopRight }

/// <summary>Paragraph style. Headings are centred with a blank line before them (convention to be confirmed).</summary>
public enum ParagraphStyle { Body, Heading1, Heading2, Heading3 }

/// <summary>Job profile: table + paper + layout choices (design doc sections 5–6). Defaults are provisional.</summary>
public sealed record BrailleProfile
{
    /// <summary>Main liblouis table file: th-g0.utb (uncontracted), th-g1.utb (partial), th-g2.ctb (full contraction).</summary>
    public string Table { get; init; } = "th-g1.utb";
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
    /// <summary>Treat lines starting with # / ## / ### as headings (Markdown, Notepad++).</summary>
    public bool MarkdownHeadings { get; init; }

    public string Name { get; init; } = "default";

    /// <summary>Computes cells/lines from paper size (mm), margins (mm) and cell/line pitch (mm).</summary>
    public static (int Cells, int Lines) FitPaper(double widthMm, double heightMm, double marginMm = 12.7,
        double cellPitchMm = 6.2, double linePitchMm = 10.0) =>
        ((int)Math.Floor((widthMm - 2 * marginMm) / cellPitchMm), (int)Math.Floor((heightMm - 2 * marginMm) / linePitchMm));

    public static readonly IReadOnlyDictionary<string, (double W, double H)> Papers = new Dictionary<string, (double, double)>
    {
        ["braille-11x11.5"] = (279.4, 292.1),
        ["a4"] = (210, 297),
        ["a4-landscape"] = (297, 210),
        ["letter"] = (215.9, 279.4),
        ["tractor-11x8.5"] = (279.4, 215.9),
    };
}
