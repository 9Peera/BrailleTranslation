using System.Text;
using System.Text.RegularExpressions;

namespace ThaiBraille.Core.Formatting;

/// <summary>How the text is laid out before translation.</summary>
public enum FormatMode
{
    /// <summary>As typed: every line a paragraph, spaces kept (the behaviour before automatic formatting).</summary>
    Original,
    /// <summary>All the rules of <see cref="FormatRules"/>.</summary>
    Auto,
    /// <summary>The rules switched on in <see cref="BrailleProfile.FormatRules"/>.</summary>
    Custom,
}

/// <summary>The automatic formatting rules (each can be switched off in Custom mode).</summary>
public sealed record FormatRules
{
    /// <summary>Runs of spaces and tabs become one space; spaces at line ends go.</summary>
    public bool CollapseSpaces { get; init; } = true;
    /// <summary>No space before , . ; : ! ? ) ] } and none after ( [ {.</summary>
    public bool TidyPunctuation { get; init; } = true;
    /// <summary>Lines broken in the middle of a paragraph (Notepad, PDF, OCR) are joined again.</summary>
    public bool JoinLines { get; init; } = true;
    /// <summary>Headings recognised in plain text (บทที่ …, the title line, numbered section titles).</summary>
    public bool DetectHeadings { get; init; } = true;
    /// <summary>Numbered and bulleted lists: first line at cell 1, runovers at cell 3.</summary>
    public bool DetectLists { get; init; } = true;
    /// <summary>Text that is not a paragraph (short single lines) starts at cell 1.</summary>
    public bool FlushLeftShortLines { get; init; } = true;

    public static readonly FormatRules All = new();
}

/// <summary>A correction of the automatic layout, kept with the document: the paragraph starting with
/// <see cref="Key"/> is laid out as <see cref="Kind"/>: body, block, heading1-3, list, list2, list3,
/// break (a paragraph starts at the line or words given), join (the line continues the paragraph above).</summary>
public sealed record FormatOverride(string Key, string Kind);

/// <summary>A layout decision the program guessed, for the proofreader (start/length in the original text).</summary>
public sealed record FormatReview(int Start, int Length, string Text, string Flag);

public sealed class FormatStats
{
    public int SpacesCollapsed, LinesJoined, BlankLinesRemoved, Headings, ListItems, Blocks, Paragraphs, Overrides;

    public bool Any => SpacesCollapsed + LinesJoined + BlankLinesRemoved + Headings + ListItems + Blocks > 0;
}

/// <summary>
/// Automatic braille formatting, done on the text before translation: spaces, joined lines, paragraphs, lists,
/// headings and non-paragraph lines. Produces the new text (one paragraph per line), a map from each new character
/// to the original one, a style per paragraph, the guesses to check, and counts for the format report.
/// </summary>
public static class AutoFormatter
{
    public sealed record Result(string Text, int[] Map, List<ParagraphStyle> Styles, List<FormatReview> Review, FormatStats Stats);

    private static readonly Regex ListStart = new(
        @"^(?:[0-9]{1,3}[.)]|[๐-๙]{1,3}[.)]|\(\s*[0-9๐-๙]{1,3}\s*\)|[ก-ฮ][.)]|[a-zA-Z][.)]|[-•*–▪●○◦])\s+\S",
        RegexOptions.CultureInvariant);
    private static readonly Regex HeadingWord = new(
        @"^(?:บทที่|ภาคที่|ส่วนที่|หมวดที่|ตอนที่|บทนำ|บทสรุป|คำนำ|สารบัญ|ภาคผนวก|บรรณานุกรม|chapter\b|part\b|appendix\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SectionNumber = new(@"^(?:[0-9]+|[๐-๙]+)(?:\.(?:[0-9]+|[๐-๙]+))+\.?\s+\S", RegexOptions.CultureInvariant);
    private static readonly Regex MarkerOnly = new(@"^\s*(?:\[\[[^\]\n]{1,400}\]\]\s*)+$", RegexOptions.CultureInvariant);

    private const string OpenPunct = "([{";
    private const string ClosePunct = ",.;:!?)]}";

    private sealed class Line
    {
        public int Start, End;      // original text range without \r
        public int Lead;            // leading indent (tab = 4)
        public string Content = ""; // trimmed
        public int ContentStart;    // original index of Content[0]
        public bool Blank, Marker;
    }

    private sealed class Para
    {
        public readonly StringBuilder Text = new();
        public readonly List<int> Map = new();
        public int Lines, Lead, SourceStart, Level;
        public bool List, BlankBefore, BlankAfter, MarkerLine, Indented;
        public ParagraphStyle? Caller;
        public ParagraphStyle Style = ParagraphStyle.Body;
        public bool Guessed;
        public string? ForcedKind;
        public int FirstLineLength;
    }

    /// <param name="callerStyles">Styles from the program (Word: one per paragraph); lines are then never joined.</param>
    /// <param name="textWidth">Cells of text per braille line (a shorter single line is not a paragraph).</param>
    public static Result Apply(string text, FormatRules rules, IReadOnlyList<ParagraphStyle>? callerStyles,
        IReadOnlyList<FormatOverride>? overrides, int textWidth, bool markdown = false)
    {
        var stats = new FormatStats();
        var review = new List<FormatReview>();
        var lines = SplitLines(text);
        bool fromProgram = callerStyles is { Count: > 0 };
        overrides ??= Array.Empty<FormatOverride>();

        // Typical width of a wrapped line: lines this long probably continue on the next one.
        var lengths = lines.Where(l => !l.Blank && !l.Marker).Select(l => l.Content.Length).OrderBy(n => n).ToList();
        // Text broken at a fixed width (Notepad with Enter at each line end, PDF, OCR) has many lines of about the
        // same length; text with one paragraph per line has lines of all lengths and is never joined.
        int typical = lengths.Count >= 4 ? lengths[(int)(lengths.Count * 0.9)] : 0;
        int inBand = lengths.Count(n => n >= typical * 0.8 && n <= typical * 1.05);
        bool wrapped = rules.JoinLines && !fromProgram && typical >= 30 && typical <= 160 && inBand >= Math.Max(3, lengths.Count * 0.35);
        int fullLine = (int)(typical * 0.7);
        int minLead = lines.Where(l => !l.Blank && !l.Marker).Select(l => l.Lead).DefaultIfEmpty(0).Min();

        var paras = new List<Para>();
        Para? cur = null;
        var pendingMarkers = new List<Line>();
        bool blankBefore = true;
        int prevLength = 0;

        void Flush()
        {
            foreach (var m in pendingMarkers)
            {
                var mp = new Para { MarkerLine = true, SourceStart = m.ContentStart };
                AppendPiece(mp, text, m.ContentStart, m.Content.Length, rules, stats, ref review);
                paras.Add(mp);
            }
            pendingMarkers.Clear();
        }

        for (int li = 0; li < lines.Count; li++)
        {
            var ln = lines[li];
            int paragraphIndex = li;   // caller styles are per source line (one Word paragraph each)
            if (ln.Blank)
            {
                if (cur != null) cur.BlankAfter = true;
                if (!fromProgram) { cur = null; blankBefore = true; }
                stats.BlankLinesRemoved++;
                continue;
            }
            if (ln.Marker && !fromProgram) { pendingMarkers.Add(ln); continue; }

            var content = ln.Content;
            bool isList = rules.DetectLists && ListStart.IsMatch(content) && !(markdown && content.StartsWith("#"));
            bool heading = markdown && content.StartsWith("#");
            var forced = Match(overrides, content);
            bool startsNew = fromProgram || cur == null || blankBefore || ln.Lead > minLead || isList || heading
                             || !wrapped || prevLength < fullLine || EndsSentence(cur.Text)
                             || (rules.DetectHeadings && HeadingWord.IsMatch(content)) || forced is not null
                             || cur.Lines == 0 || cur.FirstLineLength == 0;
            if (cur != null && !startsNew && KindOverride(overrides, content, "break")) startsNew = true;
            // "join": the proofreader said this line continues the paragraph above.
            if (cur != null && startsNew && !fromProgram && !isList && KindOverride(overrides, content, "join")) startsNew = false;

            if (!startsNew)
            {
                // Same paragraph: Thai joins Thai without a space (a printed line ends at a word break).
                char a = cur!.Text.Length > 0 ? cur.Text[^1] : ' ', b = content[0];
                if (pendingMarkers.Count > 0)
                    foreach (var m in pendingMarkers) { cur.Text.Append(' '); cur.Map.Add(m.ContentStart); AppendPiece(cur, text, m.ContentStart, m.Content.Length, rules, stats, ref review); }
                pendingMarkers.Clear();
                if (!(IsThai(a) && IsThai(b))) { cur.Text.Append(' '); cur.Map.Add(ln.ContentStart); }
                AppendPiece(cur, text, ln.ContentStart, content.Length, rules, stats, ref review);
                cur.Lines++;
                stats.LinesJoined++;
                review.Add(new FormatReview(ln.ContentStart, Math.Min(20, content.Length), Snippet(content), "FormatJoined"));
            }
            else
            {
                Flush();
                cur = new Para
                {
                    SourceStart = ln.ContentStart, Lead = ln.Lead, Lines = 1, List = isList, BlankBefore = blankBefore,
                    Indented = ln.Lead > minLead, FirstLineLength = content.Length, ForcedKind = forced,
                    Caller = fromProgram && paragraphIndex < callerStyles!.Count ? callerStyles[paragraphIndex] : null,
                };
                AppendPiece(cur, text, ln.ContentStart, content.Length, rules, stats, ref review);
                paras.Add(cur);
            }
            blankBefore = false;
            prevLength = content.Length;
        }
        Flush();

        // ---- classify
        var real = paras.Where(p => !p.MarkerLine).ToList();
        // List levels: the least indented items are level 1, each further indent step one level deeper.
        int listLead = real.Where(p => p.List).Select(p => p.Lead).DefaultIfEmpty(0).Min();
        int leadUnit = real.Where(p => p.List && p.Lead > listLead).Select(p => p.Lead - listLead).DefaultIfEmpty(2).Min();
        for (int i = 0; i < real.Count; i++)
        {
            var p = real[i];
            var t = p.Text.ToString();
            bool shortLine = p.Lines == 1 && t.Length < Math.Max(12, textWidth * 0.8);
            var next = i + 1 < real.Count ? real[i + 1] : null;
            if (p.ForcedKind is not null) { p.Style = KindStyle(p.ForcedKind, p); stats.Overrides++; continue; }
            if (p.Caller is ParagraphStyle cs && cs != ParagraphStyle.Body) { p.Style = cs; continue; }
            if (markdown && t.StartsWith("#")) { p.Style = ParagraphStyle.Body; continue; }   // StripMarkup decides
            if (p.List)
            {
                p.Level = Math.Clamp(1 + (p.Lead - listLead) / Math.Max(1, leadUnit), 1, 3);
                p.Style = p.Level switch { 1 => ParagraphStyle.List1, 2 => ParagraphStyle.List2, _ => ParagraphStyle.List3 };
                stats.ListItems++;
                p.Guessed = true;
                continue;
            }
            if (rules.DetectHeadings && p.Caller is null && t.Length <= Math.Max(40, textWidth) && p.Lines == 1)
            {
                bool alone = p.BlankBefore || i == 0;
                bool title = i == 0 && real.Count > 1 && t.Length < textWidth && !EndsSentence(p.Text) && !next!.List
                             && (p.BlankAfter || next.Lines > 1 || next.Text.Length > t.Length * 2);
                if (HeadingWord.IsMatch(t) || title) { p.Style = ParagraphStyle.Heading1; p.Guessed = true; stats.Headings++; continue; }
                if (SectionNumber.IsMatch(t) && alone && (p.BlankAfter || next == null || next.Lines > 1)) { p.Style = ParagraphStyle.Heading2; p.Guessed = true; stats.Headings++; continue; }
            }
            if (rules.FlushLeftShortLines && shortLine && !p.Indented) { p.Style = ParagraphStyle.Block; stats.Blocks++; continue; }
            p.Style = ParagraphStyle.Body;
            stats.Paragraphs++;
        }
        foreach (var p in real.Where(p => p.Guessed))
        {
            var t = p.Text.ToString();
            review.Add(new FormatReview(p.SourceStart, Math.Min(20, t.Length), Snippet(t), p.List ? "FormatList" : "FormatHeading"));
        }

        // ---- output: one paragraph per line
        var sb = new StringBuilder(text.Length);
        var map = new List<int>(text.Length);
        var styles = new List<ParagraphStyle>();
        foreach (var p in paras)
        {
            if (sb.Length > 0) { sb.Append('\n'); map.Add(p.SourceStart > 0 ? p.SourceStart - 1 : 0); }
            sb.Append(p.Text);
            map.AddRange(p.Map);
            styles.Add(p.MarkerLine ? ParagraphStyle.Body : p.Style);
        }
        review.Sort((x, y) => x.Start.CompareTo(y.Start));
        return new Result(sb.ToString(), map.ToArray(), styles, review, stats);
    }

    /// <summary>The key a correction is stored under: the first words of a paragraph, spaces collapsed.</summary>
    public static string KeyOf(string text)
    {
        var t = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        return t.Length > 30 ? t[..30] : t;
    }

    private static string? Match(IReadOnlyList<FormatOverride> overrides, string content)
    {
        if (overrides.Count == 0) return null;
        var key = KeyOf(content);
        foreach (var o in overrides)
            if (o.Kind != "break" && o.Kind != "join" && o.Key.Length > 0 && key.StartsWith(o.Key, StringComparison.Ordinal)) return o.Kind;
        return null;
    }

    private static bool KindOverride(IReadOnlyList<FormatOverride> overrides, string content, string kind)
    {
        var key = KeyOf(content);
        return overrides.Any(o => o.Kind == kind && o.Key.Length > 0 && key.StartsWith(o.Key, StringComparison.Ordinal));
    }

    private static ParagraphStyle KindStyle(string kind, Para p) => kind switch
    {
        "block" => ParagraphStyle.Block,
        "heading1" => ParagraphStyle.Heading1,
        "heading2" => ParagraphStyle.Heading2,
        "heading3" => ParagraphStyle.Heading3,
        "list" => ParagraphStyle.List1,
        "list2" => ParagraphStyle.List2,
        "list3" => ParagraphStyle.List3,
        _ => ParagraphStyle.Body,
    };

    /// <summary>A line ending in : . ! ? (Latin text, list introductions) ends its paragraph.</summary>
    private static bool EndsSentence(StringBuilder t)
    {
        int i = t.Length - 1;
        while (i >= 0 && t[i] == ' ') i--;
        return i >= 0 && ":.!?".IndexOf(t[i]) >= 0;
    }

    private static string Snippet(string s) => s.Length > 40 ? s[..40] + "…" : s;

    private static bool IsThai(char c) => c >= '฀' && c <= '๿';

    private static bool IsSpace(char c) => c == ' ' || c == '\t' || c == ' ' || c == ' ' || c == ' ' || c == '　' || c == '​';

    /// <summary>Appends text[start..start+len) to the paragraph, collapsing spaces and tidying punctuation.</summary>
    private static void AppendPiece(Para p, string text, int start, int len, FormatRules rules, FormatStats stats, ref List<FormatReview> review)
    {
        for (int i = start; i < start + len; i++)
        {
            char c = text[i];
            if (IsSpace(c))
            {
                if (!rules.CollapseSpaces) { p.Text.Append(c == '\t' ? ' ' : c); p.Map.Add(i); continue; }
                int j = i;
                while (j + 1 < start + len && IsSpace(text[j + 1])) j++;
                bool lastPiece = j + 1 >= start + len;
                char before = p.Text.Length > 0 ? p.Text[^1] : ' ';
                char after = lastPiece ? ' ' : text[j + 1];
                bool drop = lastPiece || p.Text.Length == 0
                            || (rules.TidyPunctuation && (ClosePunct.IndexOf(after) >= 0 && !IsDecimalStart(text, j + 1) || OpenPunct.IndexOf(before) >= 0));
                if (j > i || c != ' ' || drop) stats.SpacesCollapsed++;
                if (!drop) { p.Text.Append(' '); p.Map.Add(i); }
                i = j;
                continue;
            }
            p.Text.Append(c); p.Map.Add(i);
        }
    }

    private static bool IsDecimalStart(string text, int i) =>
        i + 1 < text.Length && text[i] == '.' && (char.IsDigit(text[i + 1]) || (text[i + 1] >= '๐' && text[i + 1] <= '๙'));

    private static List<Line> SplitLines(string text)
    {
        var lines = new List<Line>();
        int i = 0;
        while (i <= text.Length)
        {
            int end = text.IndexOf('\n', i);
            if (end < 0) end = text.Length;
            int e = end;
            if (e > i && text[e - 1] == '\r') e--;
            var l = new Line { Start = i, End = e };
            int k = i, lead = 0;
            while (k < e && IsSpace(text[k])) { lead += text[k] == '\t' ? 4 : 1; k++; }
            int last = e;
            while (last > k && IsSpace(text[last - 1])) last--;
            l.Lead = lead;
            l.ContentStart = k;
            l.Content = text[k..last];
            l.Blank = l.Content.Length == 0;
            l.Marker = !l.Blank && MarkerOnly.IsMatch(l.Content);
            lines.Add(l);
            i = end + 1;
        }
        // The text's final newline does not make an extra empty line.
        if (lines.Count > 1 && lines[^1].Blank && lines[^1].Start == text.Length) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
