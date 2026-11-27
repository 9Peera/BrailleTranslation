using ThaiBraille.Core.Native;
using ThaiBraille.Core.Text;

namespace ThaiBraille.Core.Segmentation;

/// <summary>
/// Layered Thai segmentation (design doc section 11):
///  1. forced words (corrections / organisation dictionary) win, but only at existing word boundaries,
///  2. ICU word break is the primary segmentation,
///  3. dictionary maximal matching is a second opinion; crossing disagreements are flagged for review,
///  4. syllable matching supplies break points inside words that are longer than a line.
/// </summary>
public sealed class ThaiSegmenter
{
    private readonly WordTrie _words;
    private readonly MaximalMatcher _wordMatcher;
    private readonly MaximalMatcher _syllableMatcher;
    private readonly List<ForcedWord> _domain = new();

    /// <param name="domainWords">Organisation/domain words (e.g. ผู้พิการทางการเห็น) that act as forced words.</param>
    public ThaiSegmenter(WordTrie words, WordTrie syllables, IEnumerable<string>? domainWords = null)
    {
        _words = words;
        foreach (var w in domainWords ?? Array.Empty<string>())
        {
            _words.Add(w);
            _domain.Add(new ForcedWord(w, Array.Empty<int>()));
        }
        _wordMatcher = new MaximalMatcher(_words);
        _syllableMatcher = new MaximalMatcher(syllables);
    }

    public static ThaiSegmenter LoadDefault()
    {
        var extra = DataPaths.Dict("words_extra_th.txt");
        var domain = File.Exists(extra)
            ? File.ReadLines(extra).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList()
            : new List<string>();
        return new(WordTrie.FromFile(DataPaths.Dict("words_th.txt")), WordTrie.FromFile(DataPaths.Dict("syllables_th.txt")), domain);
    }

    public int DomainWordCount => _domain.Count;

    public WordTrie Words => _words;

    public List<Segment> Segment(string text, IReadOnlySet<int>? hints = null, IReadOnlyList<ForcedWord>? forced = null)
    {
        hints ??= new HashSet<int>();
        // Domain words first; correction rules added after them win for the same word.
        var forcedTrie = new WordTrie();
        foreach (var f in _domain) forcedTrie.Add(f.Text, f);
        foreach (var f in forced ?? Array.Empty<ForcedWord>()) forcedTrie.Add(f.Text, f);

        var result = new List<Segment>();
        var spans = Icu.WordSpans(text);
        int idx = 0;
        while (idx < spans.Count)
        {
            var sp = spans[idx];
            if (IsThaiSpan(text, sp))
            {
                var icuB = new SortedSet<int> { sp.Start };
                int j = idx;
                while (j < spans.Count && IsThaiSpan(text, spans[j])) { icuB.Add(spans[j].End); j++; }
                result.AddRange(SegmentThaiRun(text, icuB, hints, forcedTrie));
                idx = j;
            }
            else
            {
                result.AddRange(NonThai(text, sp));
                idx++;
            }
        }
        return result;
    }

    private static bool IsThaiSpan(string text, IcuSpan sp)
    {
        for (int i = sp.Start; i < sp.End; i++) if (!ThaiChars.IsThaiLetter(text[i])) return false;
        return true;
    }

    private static IEnumerable<Segment> NonThai(string text, IcuSpan sp)
    {
        // Split newlines out so the formatter sees paragraph ends.
        int s = sp.Start;
        for (int i = sp.Start; i <= sp.End; i++)
        {
            if (i == sp.End || text[i] == '\n')
            {
                if (i > s) yield return Make(text, s, i);
                if (i < sp.End) yield return new Segment(i, 1, "\n", SegmentKind.Newline);
                s = i + 1;
            }
        }

        static Segment Make(string text, int s, int e)
        {
            var t = text.Substring(s, e - s);
            var kind = t.All(char.IsWhiteSpace) ? SegmentKind.Space
                : t.All(c => char.IsDigit(c) || ThaiChars.IsThaiDigit(c) || c is ',' or '.') ? SegmentKind.Number
                : SegmentKind.Other;
            return new Segment(s, e - s, t, kind);
        }
    }

    private IEnumerable<Segment> SegmentThaiRun(string text, SortedSet<int> icuB, IReadOnlySet<int> hints, WordTrie forcedTrie)
    {
        int rs = icuB.Min, re = icuB.Max;
        foreach (var h in hints) if (h > rs && h < re) icuB.Add(h);

        var dictB = new SortedSet<int>(_wordMatcher.Boundaries(text, rs, re));
        foreach (var h in hints) if (h > rs && h < re) dictB.Add(h);

        // 1. Forced words, only where both edges are an existing boundary (never inside a word: ตาก ≠ ตากลม).
        var candidates = new SortedSet<int>(icuB); candidates.UnionWith(dictB);
        var forcedSpans = new List<(int S, int E, ForcedWord W)>();
        int coveredUntil = rs;
        foreach (var p in candidates)
        {
            if (p < coveredUntil || p >= re) continue;
            (int E, ForcedWord W)? best = null;
            foreach (var (e, payload) in forcedTrie.PrefixesAt(text, p, re))
                if (candidates.Contains(e)) best = (e, (ForcedWord)payload!);
            if (best is { } b) { forcedSpans.Add((p, b.E, b.W)); coveredUntil = b.E; }
        }

        // 2. Primary boundaries = ICU, overridden inside forced spans.
        var primary = new SortedSet<int>(icuB.Where(x => !forcedSpans.Any(f => x > f.S && x < f.E)));
        foreach (var f in forcedSpans)
        {
            primary.Add(f.S); primary.Add(f.E);
            foreach (var ib in f.W.InnerBoundaries) primary.Add(f.S + ib);
        }

        var cuts = primary.ToList();
        var disputed = DisputedRanges(cuts, dictB.ToList());
        for (int k = 0; k + 1 < cuts.Count; k++)
        {
            int a = cuts[k], b = cuts[k + 1];
            var word = text.Substring(a, b - a);
            var f = forcedSpans.FirstOrDefault(x => a >= x.S && b <= x.E);
            bool isForced = f.W is not null;
            var flags = ReviewFlag.None;
            if (!isForced)
            {
                if (disputed.Any(d => d.S < b && d.E > a)) flags |= ReviewFlag.SegmentationDisputed;
                var core = word.TrimEnd('\u0E46'); // ไม้ยมก: เด็กๆ is known when เด็ก is
                if (core.Length > 1 && !_words.Contains(core) && !IsCompoundOfKnown(text, a, a + core.Length)) flags |= ReviewFlag.UnknownWord;
            }
            bool wholeForced = isForced && f.S == a && f.E == b;
            yield return new Segment(a, b - a, word, SegmentKind.ThaiWord)
            {
                Flags = flags,
                RuleId = isForced ? f.W!.RuleId : null,
                BrailleOverride = wholeForced ? f.W!.BrailleOverride : null,
                Replacement = wholeForced ? f.W!.Replacement : null,
                InnerBreaks = InnerBreaks(text, a, b),
            };
        }
    }

    /// <summary>
    /// Ranges where the two segmentations cross (a segment of one partially overlaps a segment of the
    /// other). Pure granularity differences (คนขับรถ vs คน|ขับ|รถ) are not disputes.
    /// Every primary word touching a crossing dictionary segment is flagged (ถูก and วาง, not just ถูก).
    /// </summary>
    private static List<(int S, int E)> DisputedRanges(List<int> primary, List<int> dict)
    {
        var ranges = new List<(int, int)>();
        for (int i = 0; i + 1 < dict.Count; i++)
        {
            int c = dict[i], d = dict[i + 1];
            for (int k = 0; k + 1 < primary.Count; k++)
            {
                int a = primary[k], b = primary[k + 1];
                if (b <= c || a >= d) continue;
                bool inside = c >= a && d <= b, contains = c <= a && d >= b;
                if (!inside && !contains) { ranges.Add((Math.Min(a, c), Math.Max(b, d))); }
            }
        }
        return ranges;
    }

    private bool IsCompoundOfKnown(string text, int a, int b)
    {
        _wordMatcher.Match(text, a, b, out int unknown);
        return unknown == 0;
    }

    private int[] InnerBreaks(string text, int a, int b)
    {
        if (b - a < 4) return Array.Empty<int>();
        var cuts = _syllableMatcher.Boundaries(text, a, b);
        var inner = cuts.Where(x => x > a && x < b && ThaiChars.IsClusterBoundary(text, x)).Select(x => x - a).ToList();
        return inner.ToArray();
    }
}
