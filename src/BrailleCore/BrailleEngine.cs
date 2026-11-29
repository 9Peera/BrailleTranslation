using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core;

public sealed record TranslationResult(
    NormalizedText Normalized,
    IReadOnlyList<Segment> Segments,
    IReadOnlyList<BrailleToken> Tokens,
    BrailleDocument Document,
    IReadOnlyList<long> AppliedRuleIds,
    IReadOnlyList<ParagraphStyle> Styles,
    int[] OriginalMap)
{
    /// <summary>Segments that need a human look (disputed segmentation, unknown words).</summary>
    public IEnumerable<Segment> ReviewItems => Segments.Where(s => s.Flags != ReviewFlag.None);

    /// <summary>Maps a normalized-text index back to the original input index.</summary>
    public int OriginalIndex(int normalizedIndex) =>
        normalizedIndex >= 0 && normalizedIndex < OriginalMap.Length ? OriginalMap[normalizedIndex] : -1;
}

/// <summary>
/// The BrailleCore pipeline (design doc 4–5 and 13): normalize → segment (forced words from corrections,
/// ICU, dictionary second opinion, syllables) → liblouis → line/page layout.
/// </summary>
public sealed class BrailleEngine
{
    private readonly ThaiSegmenter _segmenter;
    public BrailleProfile Profile { get; }

    public BrailleEngine(BrailleProfile profile, ThaiSegmenter segmenter)
    {
        Profile = profile;
        _segmenter = segmenter;
    }

    public static BrailleEngine CreateDefault(BrailleProfile? profile = null) =>
        new(profile ?? new BrailleProfile(), ThaiSegmenter.LoadDefault());

    public ThaiSegmenter Segmenter => _segmenter;

    /// <summary>liblouis table list: the Thai table by absolute path (its includes resolve from the same folder).</summary>
    public string TableList => ResolveTable(Profile.Table);

    public static string ResolveTable(string table) =>
        Path.IsPathRooted(table) ? table : DataPaths.Table(table);

    public TranslationResult Translate(string text, RuleSet? rules = null, IReadOnlyList<ParagraphStyle>? styles = null)
    {
        var (unmarked, markMap, marks) = ExtractPrintPages(text);
        var (plain, stripMap0, markupStyles) = StripMarkup(unmarked, Profile.MarkdownHeadings);
        var stripMap = stripMap0.Select(i => i >= 0 && i < markMap.Length ? markMap[i] : i).ToArray();
        var norm = ThaiNormalizer.Normalize(plain);
        var forced = rules?.ForcedWords() ?? Array.Empty<ForcedWord>();
        var segments = _segmenter.Segment(norm.Text, norm.HintBreaks, forced);
        var tokens = new BrailleTranslator(TableList).Translate(segments, Profile.SpaceBetweenThaiWords);
        var finalStyles = styles ?? markupStyles;
        // Marker positions: unmarked text → stripped text → normalized text.
        var printMarks = new List<PrintPageMark>();
        foreach (var (pos, label) in marks)
        {
            int k = Array.FindIndex(stripMap0, i => i >= pos); if (k < 0) k = plain.Length;
            int n = Array.FindIndex(norm.SourceIndex, i => i >= k); if (n < 0) n = norm.Text.Length;
            printMarks.Add(new PrintPageMark(n, label));
        }
        var doc = Layout(tokens, finalStyles, printMarks);
        var applied = segments.Where(s => s.RuleId is not null).Select(s => s.RuleId!.Value).ToList();
        var map = norm.SourceIndex.Select(i => i >= 0 && i < stripMap.Length ? stripMap[i] : i).ToArray();
        return new TranslationResult(norm, segments, tokens, doc, applied, finalStyles, map);
    }

    /// <summary>Formats inside the margins, then places the result on the full page.</summary>
    private BrailleDocument Layout(IReadOnlyList<BrailleToken> tokens, IReadOnlyList<ParagraphStyle> styles, IReadOnlyList<PrintPageMark> marks)
    {
        var p = Profile;
        int cells = p.CellsPerLine - p.MarginLeft - p.MarginRight, lines = p.LinesPerPage - p.MarginTop - p.MarginBottom;
        if (p.MarginLeft < 0 || p.MarginRight < 0 || p.MarginTop < 0 || p.MarginBottom < 0)
            throw new ArgumentException("ระยะขอบต้องไม่ติดลบ");
        bool margins = p.MarginLeft + p.MarginRight + p.MarginTop + p.MarginBottom > 0;
        if (margins && cells < 8) throw new ArgumentException($"ระยะขอบซ้ายและขวารวมกันมากเกินไป: เหลือ {cells} ตัวอักษรต่อบรรทัด (ต้องมีอย่างน้อย 8)");
        if (margins && lines < 3) throw new ArgumentException($"ระยะขอบบนและล่างรวมกันมากเกินไป: เหลือ {lines} บรรทัดต่อหน้า (ต้องมีอย่างน้อย 3)");
        var inner = p with { CellsPerLine = cells, LinesPerPage = lines };
        var d = new LineFormatter(inner).Format(tokens, styles, PageNumberCells, marks, PrintNumberCells);
        if (p.MarginLeft == 0 && p.MarginRight == 0 && p.MarginTop == 0 && p.MarginBottom == 0) return d;
        var full = new BrailleDocument { CellsPerLine = p.CellsPerLine, LinesPerPage = p.LinesPerPage, LongWordSplits = d.LongWordSplits, HardSplits = d.HardSplits };
        foreach (var page in d.Pages)
        {
            var np = new BraillePage { Number = page.Number };
            for (int i = 0; i < p.MarginTop; i++) np.Lines.Add(new BrailleLine { Fixed = true });
            foreach (var l in page.Lines)
            {
                if (p.MarginLeft > 0 && l.Length > 0)
                {
                    l.Cells.Insert(0, new string(BrailleCells.Blank, p.MarginLeft));
                    var spans = l.Spans.Select(s => s with { CellStart = s.CellStart + p.MarginLeft }).ToList();
                    l.Spans.Clear(); l.Spans.AddRange(spans);
                }
                np.Lines.Add(l);
            }
            full.Pages.Add(np);
        }
        return full;
    }

    private readonly Dictionary<string, string> _printNumbers = new();

    /// <summary>A print page number in braille (the label of a [[หน้า n]] marker, through the active table).</summary>
    public string PrintNumberCells(string label)
    {
        if (!_printNumbers.TryGetValue(label, out var c))
            _printNumbers[label] = c = Louis.Translate(TableList, label).Cells;
        return c;
    }

    /// <summary>
    /// A print page reference marker: [[หน้า 12]] (also [[หน้าตาดี 12]], [[p 12]], [[page 12]]). The label is
    /// what follows, up to 12 characters without spaces (12, 12a, xii, ๑๒).
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex PrintPageMarker = new(
        @"\[\[\s*(?:หน้าตาดี|หน้าอ้างอิงตาดี|หน้า|page|p)\s*([^\]\s]{1,12})\s*\]\]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Removes print page markers. Returns the text, a map from each kept character to its original index,
    /// and each marker's position in the returned text with its label.</summary>
    public static (string Text, int[] Map, List<(int Pos, string Label)> Marks) ExtractPrintPages(string text)
    {
        var marks = new List<(int, string)>();
        var sb = new System.Text.StringBuilder(text.Length);
        var map = new List<int>(text.Length);
        int last = 0;
        foreach (System.Text.RegularExpressions.Match m in PrintPageMarker.Matches(text))
        {
            for (int k = last; k < m.Index; k++) { sb.Append(text[k]); map.Add(k); }
            marks.Add((sb.Length, m.Groups[1].Value));
            last = m.Index + m.Length;
        }
        for (int k = last; k < text.Length; k++) { sb.Append(text[k]); map.Add(k); }
        return (sb.ToString(), map.ToArray(), marks);
    }

    private readonly Dictionary<int, string> _pageNumbers = new();

    /// <summary>Braille page number in the active table (digits get the number sign from the table).</summary>
    public string PageNumberCells(int n)
    {
        if (!_pageNumbers.TryGetValue(n, out var c))
            _pageNumbers[n] = c = Louis.Translate(TableList, n.ToString(System.Globalization.CultureInfo.InvariantCulture)).Cells;
        return c;
    }

    /// <summary>
    /// Removes Markdown heading markers (#, ##, ###) at line starts when enabled. Returns the text,
    /// a map from each kept character to its original index, and one style per line (= paragraph).
    /// </summary>
    public static (string Text, int[] Map, List<ParagraphStyle> Styles) StripMarkup(string text, bool markdownHeadings)
    {
        var styles = new List<ParagraphStyle>();
        var sb = new System.Text.StringBuilder(text.Length);
        var map = new List<int>(text.Length);
        int i = 0;
        while (i <= text.Length)
        {
            int end = text.IndexOf('\n', i);
            if (end < 0) end = text.Length;
            var style = ParagraphStyle.Body;
            int start = i;
            if (markdownHeadings)
            {
                int h = 0;
                while (start + h < end && text[start + h] == '#' && h < 4) h++;
                if (h is >= 1 and <= 3 && start + h < end && text[start + h] == ' ')
                {
                    style = (ParagraphStyle)h;
                    start += h;
                    while (start < end && text[start] == ' ') start++;
                }
            }
            styles.Add(style);
            for (int k = start; k < end; k++) { sb.Append(text[k]); map.Add(k); }
            if (end < text.Length) { sb.Append('\n'); map.Add(end); }
            i = end + 1;
            if (end == text.Length) break;
        }
        return (sb.ToString(), map.ToArray(), styles);
    }

    /// <summary>Plain liblouis output for a single word (used to check whether a correction is still needed).</summary>
    public string TranslateWordRaw(string word) => Louis.Translate(TableList, word).Cells;
}
