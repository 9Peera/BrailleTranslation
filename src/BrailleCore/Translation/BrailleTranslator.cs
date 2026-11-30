using System.Text;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;

namespace ThaiBraille.Core.Translation;

/// <summary>Braille for one segment, with the source range it came from.</summary>
public sealed record BrailleToken(string Cells, Segment Source)
{
    /// <summary>Cell offsets inside <see cref="Cells"/> where a line may break (syllable boundaries).</summary>
    public int[] InnerBreaks { get; init; } = Array.Empty<int>();
    /// <summary>
    /// True when no clean cut exists between this token and the previous one (a contraction spans both
    /// words, or the token produced no cells of its own). The formatter never breaks a line here.
    /// </summary>
    public bool GlueToPrevious { get; init; }
}

/// <summary>
/// Translates segmented text with liblouis. Each paragraph is translated as continuous text, exactly as
/// the Thai table authors designed it (the th-g2 table contracts whole phrases across word boundaries,
/// e.g. โดยเฉพาะอย่างยิ่ง, and manages the blank cells around them). Cells are then assigned back to
/// segments through liblouis inputPos; a word boundary that falls inside a contraction is marked as glued.
/// Only boundaries a user typed explicitly ('|' in a correction) are passed to liblouis as ZWSP.
/// </summary>
public sealed class BrailleTranslator
{
    private readonly string _tableList;
    private readonly Func<string?, string>? _tableFor;
    private readonly Func<string?, int, string>? _tableAt;

    /// <param name="tableFor">Table for a script (<see cref="Scripts.Of"/>); null = one table for everything.</param>
    /// <param name="tableAt">Table for a script at a text position (sections switched by [[การแปล …]]).</param>
    public BrailleTranslator(string tableList, Func<string?, string>? tableFor = null, Func<string?, int, string>? tableAt = null)
    {
        _tableAt = tableAt;
        _tableList = tableList;
        _tableFor = tableFor;
    }

    public List<BrailleToken> Translate(IReadOnlyList<Segment> segments, bool spaceBetweenThaiWords)
    {
        var tokens = new List<BrailleToken>();
        int i = 0;
        while (i < segments.Count)
        {
            if (segments[i].Kind == SegmentKind.Newline) { tokens.Add(new BrailleToken("", segments[i])); i++; continue; }
            int j = i;
            while (j < segments.Count && segments[j].Kind != SegmentKind.Newline) j++;
            // Runs of text in one script go through that script's table (Lao, Khmer, Chinese… inside a Thai
            // document); spaces, digits and punctuation stay with the run they follow.
            foreach (var (a, b, table) in Runs(segments, i, j))
                tokens.AddRange(TranslateParagraph(segments, a, b, spaceBetweenThaiWords, table));
            i = j;
        }
        return tokens;
    }

    private IEnumerable<(int From, int To, string Table)> Runs(IReadOnlyList<Segment> segs, int from, int to)
    {
        if (_tableFor is null && _tableAt is null) { yield return (from, to, _tableList); yield break; }
        string For(string? script, int k) => _tableAt != null ? _tableAt(script, segs[k].Start) : _tableFor!(script);
        // Chinese characters in a paragraph with kana are Japanese.
        bool kana = false;
        for (int k = from; k < to && !kana; k++) kana = Scripts.Of(segs[k].Text) == "kana";
        string? current = null;
        int start = from;
        for (int k = from; k < to; k++)
        {
            var script = segs[k].IsThaiWord ? "thai" : Scripts.Of(segs[k].Replacement ?? segs[k].Text);
            if (script == "han" && kana) script = "kana";
            if (script is null) continue;                       // stays with the current run
            var table = For(script, k);
            if (current is null) { current = table; continue; }   // leading spaces/punctuation join the first run
            if (table != current) { yield return (start, k, current); start = k; current = table; }
        }
        yield return (start, to, current ?? (to > from ? For(null, from) : _tableList));
    }

    private IEnumerable<BrailleToken> TranslateParagraph(IReadOnlyList<Segment> segs, int from, int to, bool spaceBetween, string? table = null)
    {
        int n = to - from;
        var sb = new StringBuilder();
        var owner = new List<int>();           // per char of t: segment offset; -1 = user boundary ZWSP
        var segStartInT = new int[n];
        for (int s = 0; s < n; s++)
        {
            segStartInT[s] = sb.Length;
            var text = segs[from + s].Replacement?.Replace('|', ThaiChars.Zwsp) ?? segs[from + s].Text;
            foreach (var c in text) { sb.Append(c); owner.Add(c == ThaiChars.Zwsp ? -1 : s); }
        }
        var t = sb.ToString();
        var lr = Louis.Translate(table ?? _tableList, t);

        var cells = new StringBuilder[n];
        var cellSrc = new List<int>[n];
        var glue = new bool[n];
        for (int k = 0; k < n; k++) { cells[k] = new StringBuilder(); cellSrc[k] = new List<int>(); }

        int maxOwner = 0;
        for (int k = 0; k < lr.Cells.Length; k++)
        {
            int src = Math.Clamp(lr.InputPos[k], 0, Math.Max(0, owner.Count - 1));
            char cell = lr.Cells[k];
            int o = owner.Count == 0 ? 0 : owner[src];
            if (o == -1)
            {
                // Blank from a user-typed boundary: drop it unless words are spaced.
                if (cell == BrailleCells.Blank && !spaceBetween) continue;
                o = NextOwner(owner, src);
            }
            if (o < maxOwner)
            {
                // Cell belongs to an earlier word but comes after a later word's cells:
                // the words are interleaved by a contraction, so no clean break between them.
                for (int g = o + 1; g <= maxOwner; g++) glue[g] = true;
                o = maxOwner;
            }
            maxOwner = o;
            cells[o].Append(cell);
            cellSrc[o].Add(src);
        }

        for (int s = 0; s < n; s++)
        {
            var seg = segs[from + s];
            var c = seg.BrailleOverride ?? cells[s].ToString();
            var inner = new List<int>();
            if (seg.BrailleOverride is null && seg.Replacement is null)
            {
                foreach (var r in seg.InnerBreaks)
                {
                    int cut = CleanCut(cellSrc[s], segStartInT[s] + r);
                    if (cut > 0 && cut < c.Length && !inner.Contains(cut)) inner.Add(cut);
                }
            }
            bool glued = s > 0 && (glue[s] || c.Length == 0);
            if (spaceBetween && s > 0 && !glued && seg.IsThaiWord && segs[from + s - 1].IsThaiWord
                && c.Length > 0 && c[0] != BrailleCells.Blank && cells[s - 1].Length > 0 && cells[s - 1][^1] != BrailleCells.Blank)
                yield return new BrailleToken(BrailleCells.Blank.ToString(), new Segment(seg.Start, 0, "", SegmentKind.Space));
            yield return new BrailleToken(c, seg) { InnerBreaks = inner.OrderBy(x => x).ToArray(), GlueToPrevious = glued };
        }
    }

    private static int NextOwner(List<int> owner, int from)
    {
        for (int i = from; i < owner.Count; i++) if (owner[i] >= 0) return owner[i];
        for (int i = from; i >= 0; i--) if (owner[i] >= 0) return owner[i];
        return 0;
    }

    /// <summary>
    /// Cell index where a word's braille can be cut so that every cell before it comes from text before
    /// <paramref name="boundary"/> and every cell after it from text after. Thai braille reorders some
    /// vowels (เจ้า → จ, เ–า, ้), so the text position alone does not give the cell position.
    /// Returns -1 when no clean cut exists (the cells of the two syllables interleave).
    /// </summary>
    internal static int CleanCut(IReadOnlyList<int> cellSources, int boundary)
    {
        int cut = -1;
        for (int k = 0; k < cellSources.Count; k++)
            if (cellSources[k] >= boundary) { cut = k; break; }
        if (cut <= 0) return -1;
        for (int k = cut; k < cellSources.Count; k++)
            if (cellSources[k] < boundary) return -1;
        return cut;
    }
}
