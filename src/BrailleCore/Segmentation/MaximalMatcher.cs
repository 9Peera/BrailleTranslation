using ThaiBraille.Core.Text;

namespace ThaiBraille.Core.Segmentation;

/// <summary>
/// Dictionary maximal matching (newmm-style): chooses the split with the fewest unknown characters,
/// then the fewest units. Splits are only allowed at Thai cluster boundaries. Used for words
/// (second opinion beside ICU) and for syllables (break points inside words too long for a line).
/// </summary>
public sealed class MaximalMatcher
{
    private readonly WordTrie _dict;
    public MaximalMatcher(WordTrie dict) => _dict = dict;

    /// <summary>Returns boundaries (absolute indices, including start and end) for text[start..end).</summary>
    public List<int> Boundaries(string text, int start, int end) => Match(text, start, end, out _);

    /// <summary>Same as <see cref="Boundaries"/>, also reporting how many characters were not in the dictionary.</summary>
    public List<int> Match(string text, int start, int end, out int unknownChars)
    {
        int n = end - start;
        var unk = new int[n + 1];
        var cnt = new int[n + 1];
        var back = new int[n + 1];
        for (int i = 1; i <= n; i++) { unk[i] = int.MaxValue; cnt[i] = int.MaxValue; }

        for (int i = 0; i < n; i++)
        {
            if (unk[i] == int.MaxValue) continue;
            int abs = start + i;
            foreach (var (e, _) in _dict.PrefixesAt(text, abs, end))
            {
                if (ThaiChars.IsClusterBoundary(text, e)) Relax(i, e - start, unk[i], cnt[i] + 1);
            }
            // Unknown step: advance to the next cluster boundary (one character cluster).
            int k = abs + 1;
            while (k < end && !ThaiChars.IsClusterBoundary(text, k)) k++;
            Relax(i, k - start, unk[i] + (k - abs), cnt[i] + 1);
        }

        // Ties keep the first path found, which is deterministic but arbitrary: real ambiguities
        // (ถูก|วาง vs ถู|กวาง) are exactly what the ICU comparison flags as disputed.
        void Relax(int from, int to, int u, int c)
        {
            if (u < unk[to] || (u == unk[to] && c < cnt[to])) { unk[to] = u; cnt[to] = c; back[to] = from; }
        }

        var cuts = new List<int>();
        for (int p = n; p > 0; p = back[p]) cuts.Add(start + p);
        cuts.Add(start);
        cuts.Reverse();
        unknownChars = unk[n];
        return MergeUnknownRuns(text, cuts);
    }

    /// <summary>Joins consecutive unknown single clusters so an unknown word stays one unit.</summary>
    private List<int> MergeUnknownRuns(string text, List<int> cuts)
    {
        var merged = new List<int> { cuts[0] };
        bool prevUnknown = false;
        for (int i = 1; i < cuts.Count; i++)
        {
            int s = cuts[i - 1], e = cuts[i];
            bool unknown = !_dict.Contains(text.Substring(s, e - s));
            if (unknown && prevUnknown) merged[^1] = e;
            else merged.Add(e);
            prevUnknown = unknown;
        }
        return merged;
    }
}
