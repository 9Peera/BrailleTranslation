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
    /// <summary>Layout guesses to check (joined lines, headings, lists), in original-text positions.</summary>
    public IReadOnlyList<FormatReview> FormatReview { get; init; } = Array.Empty<FormatReview>();
    /// <summary>What the automatic formatting changed.</summary>
    public FormatStats FormatStats { get; init; } = new();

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
    public string TableList => ResolveTable(TableCatalog.Loadable(Profile.Table));

    /// <summary>Table for Thai text: the main table when it is Thai, else the chosen Thai table.</summary>
    public string ThaiTableList => TableCatalog.IsThai(Profile.Table) ? TableList : ResolveTable(Profile.ThaiTable);

    /// <summary>
    /// The table for text in <paramref name="script"/>: Thai → the Thai table; Latin, digits and punctuation → the
    /// main table (the Thai tables carry the chosen English code); another script → the main table when it is that
    /// language, else the table chosen for the script, else the catalogue's default for it.
    /// </summary>
    public string TableFor(string? script)
    {
        var main = TableCatalog.Find(Profile.Table);
        if (script == "thai") return ThaiTableList;
        if (script is null || script == "latin")
            return main is null || main.Script is "thai" or "latin" ? TableList : ThaiTableList;
        if (main?.Script == script) return TableList;
        var file = Profile.LanguageTables.TryGetValue(script, out var f) ? f : TableCatalog.DefaultFor(script);
        return file is null ? TableList : ResolveTable(TableCatalog.Loadable(file));
    }

    public static string ResolveTable(string table) =>
        Path.IsPathRooted(table) ? table : DataPaths.Table(table);

    /// <param name="tables">Tables the program found in <paramref name="text"/> (Word); Markdown pipe tables are found here.</param>
    /// <param name="notes">Footnotes the program found: offset of the reference in <paramref name="text"/> and the note.</param>
    public TranslationResult Translate(string text, RuleSet? rules = null, IReadOnlyList<ParagraphStyle>? styles = null,
        IReadOnlyList<TableRegion>? tables = null, IReadOnlyList<(int At, string Text)>? notes = null,
        IReadOnlyList<GraphicRegion>? graphics = null)
    {
        // Tables become [[ตาราง n]] markers of the same length (positions keep), laid out after translation.
        var (tabled, tableData) = Tables.Extract(text, tables);
        text = tabled;
        // Automatic formatting first: the rest of the pipeline sees one paragraph per line.
        int[]? fmtMap = null;
        var fmtReview = new List<FormatReview>();
        var fmtStats = new FormatStats();
        IReadOnlyList<ParagraphStyle>? fmtStyles = null;
        if (Profile.Format != FormatMode.Original)
        {
            var rulesUsed = Profile.Format == FormatMode.Auto ? FormatRules.All : Profile.FormatRules;
            int width = Profile.CellsPerLine - Profile.MarginLeft - Profile.MarginRight;
            var af = AutoFormatter.Apply(text, rulesUsed, styles, Profile.FormatOverrides, width, Profile.MarkdownHeadings);
            text = af.Text; fmtMap = af.Map; fmtReview = af.Review; fmtStats = af.Stats; fmtStyles = af.Styles;
            styles = null;
        }
        var (unmarked, markMap, marks) = ExtractPrintPages(text);
        var (plain, stripMap0, markupStyles) = StripMarkup(unmarked, Profile.MarkdownHeadings);
        var stripMap = stripMap0.Select(i => i >= 0 && i < markMap.Length ? markMap[i] : i).ToArray();
        var norm = ThaiNormalizer.Normalize(plain);
        var forced = rules?.ForcedWords() ?? Array.Empty<ForcedWord>();
        var segments = _segmenter.Segment(norm.Text, norm.HintBreaks, forced);
        int NormPos(int pos)
        {
            int k = Array.FindIndex(stripMap0, i => i >= pos); if (k < 0) k = plain.Length;
            int n = Array.FindIndex(norm.SourceIndex, i => i >= k); return n < 0 ? norm.Text.Length : n;
        }
        // [[การแปล …]] switches the translation from that point (to the end, or to the next such marker).
        var switches = new List<(int At, BrailleEngine? Engine)>();
        string currentTable = Profile.Table;
        foreach (var (pos, label, _) in marks.Where(m => m.Label.StartsWith(TranslationMarkPrefix, StringComparison.Ordinal)))
        {
            var file = TableCatalog.ParseChoice(label[TranslationMarkPrefix.Length..], currentTable);
            currentTable = file ?? Profile.Table;
            switches.Add((NormPos(pos), file is null || file == Profile.Table ? null : Switched(file)));
        }
        marks = marks.Where(m => !m.Label.StartsWith(TranslationMarkPrefix, StringComparison.Ordinal)).ToList();
        Func<string?, int, string> tableAt = (script, at) =>
        {
            BrailleEngine? e = this;
            foreach (var sw in switches) { if (sw.At <= at) e = sw.Engine ?? this; else break; }
            return (e ?? this).TableFor(script);
        };
        var tokens = new BrailleTranslator(TableList, TableFor, switches.Count > 0 ? tableAt : null).Translate(segments, Profile.SpaceBetweenThaiWords);
        var finalStyles = styles ?? markupStyles;
        if (fmtStyles != null)   // Markdown headings (# …) win; the automatic layout decides the rest
            finalStyles = fmtStyles.Select((s, i) => i < markupStyles.Count && markupStyles[i] != ParagraphStyle.Body ? markupStyles[i] : s).ToList();
        // Marker positions: unmarked text → stripped text → normalized text.
        var map = norm.SourceIndex.Select(i => i >= 0 && i < stripMap.Length ? stripMap[i] : i).ToArray();
        if (fmtMap != null) map = map.Select(i => i >= 0 && i < fmtMap.Length ? fmtMap[i] : (fmtMap.Length > 0 && i >= fmtMap.Length ? fmtMap[^1] + 1 : i)).ToArray();
        var printMarks = marks.Select(m => m.Label.StartsWith(TableMarkPrefix, StringComparison.Ordinal)
            ? TableMark(NormPos(m.Pos), tableData, int.Parse(m.Label[TableMarkPrefix.Length..]))
            : m.Label.StartsWith(NoteMarkPrefix, StringComparison.Ordinal)
            ? new PrintPageMark(NormPos(m.Pos), "", false) { Note = m.Label[NoteMarkPrefix.Length..] }
            : m.Label.StartsWith(BreakMarkPrefix, StringComparison.Ordinal)
            ? new PrintPageMark(NormPos(m.Pos), "", false) { Break = m.Label.EndsWith('v') ? BreakKind.Volume : BreakKind.Page }
            : m.Label.StartsWith(GraphicMarkPrefix, StringComparison.Ordinal)
            ? GraphicMark(NormPos(m.Pos), m.Label[GraphicMarkPrefix.Length..])
            : new PrintPageMark(NormPos(m.Pos), m.Label, m.Header)).Where(m => m is not null).Select(m => m!).ToList();
        // pictures the program found (Word): a tactile graphic or its description where the picture is
        foreach (var g in graphics ?? Array.Empty<GraphicRegion>())
        {
            int n = Array.FindIndex(map, i => i >= g.At);
            printMarks.AddRange(GraphicMarks(n < 0 ? norm.Text.Length : n, g.Path, g.Options ?? "", g.Caption ?? ""));
        }
        // a graphic that starts a new page: the break first
        printMarks = printMarks.SelectMany(m => m.Graphic is not null && m.BreakBefore
            ? new[] { new PrintPageMark(m.At, "", false) { Break = BreakKind.Page }, m } : new[] { m }).ToList();
        // footnotes the program found (Word): the reference's place in the original text → normalized text
        foreach (var (at, note) in notes ?? Array.Empty<(int, string)>())
        {
            if (string.IsNullOrWhiteSpace(note)) continue;
            int n = Array.FindIndex(map, i => i >= at);
            printMarks.Add(new PrintPageMark(n < 0 ? norm.Text.Length : n, "", false) { Note = note });
        }
        printMarks = printMarks.OrderBy(m => m.At).ToList();
        var doc = Layout(tokens, finalStyles, printMarks);
        var applied = segments.Where(s => s.RuleId is not null).Select(s => s.RuleId!.Value).ToList();
        return new TranslationResult(norm, segments, tokens, doc, applied, finalStyles, map) { FormatReview = fmtReview, FormatStats = fmtStats };
    }

    /// <summary>
    /// [[ภาพนูน ไฟล์ ตัวเลือก คำอธิบาย]] ([[graphic file options description]]; a path with spaces in quotes): the
    /// picture as a braille-cell graphic as wide as the text area, with the description above it in braille.
    /// Options (any order, before the description): แบบ=เส้น|พื้นที่|อัตโนมัติ, เข้ม=0–255, หนา=0–5, กลับสี.
    /// </summary>
    private PrintPageMark GraphicMark(int at, string spec)
    {
        string path, caption;
        if (spec.StartsWith('"') && spec.IndexOf('"', 1) is int q && q > 0) { path = spec[1..q]; caption = spec[(q + 1)..].Trim(); }
        else { int sp = spec.IndexOf(' '); path = sp < 0 ? spec : spec[..sp]; caption = sp < 0 ? "" : spec[(sp + 1)..].Trim(); }
        if (!File.Exists(path)) throw new ArgumentException($"[[ภาพนูน …]]: ไม่พบไฟล์ภาพ {path} (ใช้ชื่อไฟล์แบบเต็ม ถ้ามีช่องว่างให้ใส่ในเครื่องหมายคำพูด)");
        var (options, rest) = Graphics.TactileGraphic.ParseOptions(caption);
        return GraphicBlock(at, path, options, rest);
    }

    /// <summary>A picture of the document: its tactile graphic (with the caption above it), or only the caption
    /// when <paramref name="path"/> is null (the picture described in words).</summary>
    private IEnumerable<PrintPageMark> GraphicMarks(int at, string? path, string optionText, string caption)
    {
        var (options, rest) = Graphics.TactileGraphic.ParseOptions(optionText);
        if (rest.Length > 0) caption = (rest + " " + caption).Trim();
        if (path is not null && !File.Exists(path)) path = null;   // the picture could not be read: its description stays
        if (path is null && caption.Trim().Length == 0) yield break;
        yield return GraphicBlock(at, path, options, caption.Trim());
    }

    private PrintPageMark GraphicBlock(int at, string? path, Graphics.TactileOptions options, string caption)
    {
        var p = Profile;
        int width = p.CellsPerLine - p.MarginLeft - p.MarginRight;
        int height = p.LinesPerPage - p.MarginTop - p.MarginBottom
            - (p.PageNumbers != PageNumberPosition.None || p.PrintPages != PrintPagePosition.None || p.RunningHead is not null ? 1 : 0);
        var cap = caption.Length == 0 ? new List<string>() : HeaderLines(caption, width);
        var rows = new List<string>();
        if (path is not null)
        {
            int cells = Math.Min(width, options.Cells ?? width);
            int lines = Math.Max(3, Math.Min(height - cap.Count, options.Lines ?? height));
            rows = Graphics.TactileGraphic.ToCells(Graphics.GrayImage.Load(path), options, cells, lines);
            if (options.Center && rows.Count > 0)
            {
                int used = rows.Max(r => r.Length), pad = Math.Max(0, (width - used) / 2);
                rows = rows.Select(r => r.Length == 0 ? r : new string(BrailleCells.Blank, pad) + r).ToList();
            }
        }
        return new PrintPageMark(at, "", false) { Graphic = cap.Concat(rows).ToList(), CaptionLines = cap.Count, BreakBefore = options.NewPage };
    }

    /// <summary>[[ตาราง n]]: the table in braille, as wide as the text area, kept on a page when it fits.</summary>
    private PrintPageMark? TableMark(int at, List<TableData> tables, int number)
    {
        if (number < 1 || number > tables.Count) return null;
        int width = Profile.CellsPerLine - Profile.MarginLeft - Profile.MarginRight;
        var (lines, _, _) = Tables.Render(tables[number - 1], width, Profile.Tables, (t, w) => HeaderLines(t, w));
        return lines.Count == 0 ? null : new PrintPageMark(at, "", false) { Graphic = lines, CaptionLines = lines.Count, IsTable = true };
    }

    private readonly Dictionary<string, BrailleEngine> _switched = new();

    /// <summary>An engine for the same document with another table ([[การแปล …]]); Thai words in a section in another
    /// language use the document's Thai grade.</summary>
    private BrailleEngine Switched(string file)
    {
        if (!_switched.TryGetValue(file, out var e))
            _switched[file] = e = new BrailleEngine(Profile with
            {
                Table = file, ThaiTable = TableCatalog.IsThai(Profile.Table) ? Profile.Table : Profile.ThaiTable,
            }, _segmenter);
        return e;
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
        var d = new LineFormatter(inner).Format(tokens, styles, PageNumberCells, marks, PrintNumberCells, HeaderLines);
        if (p.MarginsAtPrint)
        {
            // as you see: the text area, every page as long as a page (the margins come when embossing)
            foreach (var page in d.Pages)
                while (page.Lines.Count < lines) page.Lines.Add(new BrailleLine { Fixed = true });
            return d;
        }
        if (p.MarginLeft == 0 && p.MarginRight == 0 && p.MarginTop == 0 && p.MarginBottom == 0) return d;
        var full = new BrailleDocument { CellsPerLine = p.CellsPerLine, LinesPerPage = p.LinesPerPage, LongWordSplits = d.LongWordSplits, HardSplits = d.HardSplits };
        full.Volumes.AddRange(d.Volumes);   // a book keeps its volumes and page numbers (ก2…) inside the margins too
        foreach (var page in d.Pages)
        {
            var np = new BraillePage { Number = page.Number, Volume = page.Volume, Prelim = page.Prelim, Label = page.Label };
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

    private readonly Dictionary<(string, int), List<string>> _headers = new();

    /// <summary>A running head in braille, broken into lines of at most <paramref name="width"/> cells at word breaks.</summary>
    public List<string> HeaderLines(string text, int width)
    {
        if (string.IsNullOrWhiteSpace(text) || width < 4) return new List<string>();
        if (!_headers.TryGetValue((text, width), out var lines))
        {
            var e = new BrailleEngine(Profile with
            {
                CellsPerLine = width, LinesPerPage = 1000, ParagraphIndent = 0, PageNumbers = PageNumberPosition.None,
                PrintPages = PrintPagePosition.None, MarginTop = 0, MarginBottom = 0, MarginLeft = 0, MarginRight = 0,
                Format = FormatMode.Original, RunningHead = null, ReviewMarks = false, MarkdownHeadings = false, Book = new BookOptions(),
            }, _segmenter);
            var r = e.Translate(text.Replace("\n", " ").Trim(), null, new[] { ParagraphStyle.Block });
            lines = r.Document.AllLines.Select(l => l.ToString().Trim(BrailleCells.Blank)).Where(l => l.Length > 0).ToList();
            _headers[(text, width)] = lines;
        }
        return lines;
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
    /// what follows, up to 12 characters without spaces (12, 12a, xii, ๑๒). Also the running head marker
    /// [[หัวกระดาษ ชื่อบท]] ([[header …]]); [[หัวกระดาษ]] alone removes the running head.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex PrintPageMarker = new(
        @"\[\[\s*(?:(?:ตาราง|table)\s+(?<tbl>\d{1,4})\s*|(?:เชิงอรรถ|footnote|note)\s+(?<note>[^\]\n]{1,600})|(?<brk>หน้าใหม่|ขึ้นหน้าใหม่|newpage|new page|เล่มใหม่|ขึ้นเล่มใหม่|newvolume|new volume)\s*|(?:ภาพนูน|graphic|picture)\s+(?<pic>[^\]\n]{1,400})|(?:การแปล|translation)(?<trans>[^\]\n]{0,40})|(?:หัวกระดาษ|header)(?<head>[^\]\n]{0,80})|(?:หน้าตาดี|หน้าอ้างอิงตาดี|หน้า|page|p)\s*([^\]\s]{1,12})\s*)\]\]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Label prefix of a [[การแปล …]] marker in <see cref="ExtractPrintPages"/>' marks.</summary>
    public const string TranslationMarkPrefix = "\u0001";
    /// <summary>Label prefix of a [[ภาพนูน …]] marker.</summary>
    public const string GraphicMarkPrefix = "\u0002";
    /// <summary>Label prefix of a [[หน้าใหม่]] / [[เล่มใหม่]] marker ("p" / "v" after it).</summary>
    public const string BreakMarkPrefix = "\u0003";
    public const string TableMarkPrefix = "\u0004";
    public const string NoteMarkPrefix = "\u0005";

    /// <summary>Removes print page markers. Returns the text, a map from each kept character to its original index,
    /// and each marker's position in the returned text with its label.</summary>
    public static (string Text, int[] Map, List<(int Pos, string Label, bool Header)> Marks) ExtractPrintPages(string text)
    {
        var marks = new List<(int, string, bool)>();
        var sb = new System.Text.StringBuilder(text.Length);
        var map = new List<int>(text.Length);
        int last = 0;
        foreach (System.Text.RegularExpressions.Match m in PrintPageMarker.Matches(text))
        {
            for (int k = last; k < m.Index; k++) { sb.Append(text[k]); map.Add(k); }
            if (m.Groups["tbl"].Success) marks.Add((sb.Length, TableMarkPrefix + m.Groups["tbl"].Value, false));
            else if (m.Groups["note"].Success) marks.Add((sb.Length, NoteMarkPrefix + m.Groups["note"].Value.Trim(), false));
            else if (m.Groups["brk"].Success) marks.Add((sb.Length, (m.Groups["brk"].Value.Contains("เล่ม") || m.Groups["brk"].Value.Contains("vol") ? BreakMarkPrefix + "v" : BreakMarkPrefix + "p"), false));
            else if (m.Groups["pic"].Success) marks.Add((sb.Length, GraphicMarkPrefix + m.Groups["pic"].Value.Trim(), false));
            else if (m.Groups["trans"].Success) marks.Add((sb.Length, TranslationMarkPrefix + m.Groups["trans"].Value.Trim(), false));
            else if (m.Groups["head"].Success) marks.Add((sb.Length, m.Groups["head"].Value.Trim(), true));
            else marks.Add((sb.Length, m.Groups[1].Value, false));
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

/// <summary>A picture found in the document by the program (Word): where it is in the text, the picture file
/// (null = describe it in words only), its options (the [[ภาพนูน …]] words) and the caption above it.</summary>
public sealed record GraphicRegion(int At, string? Path, string? Options, string? Caption);
