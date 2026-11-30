using System.Text.RegularExpressions;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Segmentation;

namespace ThaiBraille.Core.Translation;

/// <summary>
/// Measures reading back: each sentence is translated with a table and decoded again. Reports whole sentences
/// that come back exactly, English words recovered (in order, same spelling and case) and character accuracy.
/// </summary>
public static class BackAccuracy
{
    public sealed record Score(string Table, int Sentences, int Exact, int EnglishWords, int EnglishFound, double CharAccuracy,
        IReadOnlyList<(string Expected, string Actual)> Misses)
    {
        public double EnglishRecall => EnglishWords == 0 ? 1 : (double)EnglishFound / EnglishWords;
        public override string ToString() =>
            $"{Table,-20} ประโยคตรง {Exact}/{Sentences}  คำอังกฤษ {EnglishFound}/{EnglishWords} ({EnglishRecall:P1})  ตัวอักษร {CharAccuracy:P2}";
    }

    public static Score Measure(string table, IEnumerable<string> sentences, ThaiSegmenter seg)
    {
        var engine = new BrailleEngine(new BrailleProfile
        {
            Table = table, CellsPerLine = 10_000, LinesPerPage = 1000, ParagraphIndent = 0, Format = FormatMode.Original,
        }, seg);
        var bt = BackTranslator.For(table, seg);
        int n = 0, exact = 0, enWords = 0, enFound = 0; long chars = 0, errors = 0;
        var misses = new List<(string, string)>();
        foreach (var s in sentences)
        {
            var cells = string.Concat(engine.Translate(s).Tokens.Select(t => t.Cells));
            var back = bt.Decode(cells);
            var expected = Norm(s);
            n++;
            if (Norm(back) == expected) exact++; else misses.Add((s, back));
            var want = Regex.Matches(s, "[A-Za-z][A-Za-z']*").Select(m => m.Value).ToList();
            var got = Regex.Matches(back, "[A-Za-z][A-Za-z']*").Select(m => m.Value).ToList();
            enWords += want.Count;
            enFound += Lcs(want, got);
            chars += expected.Length;
            errors += Distance(expected, Norm(back));
        }
        return new Score(table, n, exact, enWords, enFound, chars == 0 ? 1 : 1 - (double)errors / chars, misses);
    }

    private static string Norm(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    private static int Lcs(List<string> a, List<string> b)
    {
        var d = new int[a.Count + 1, b.Count + 1];
        for (int i = 1; i <= a.Count; i++)
            for (int j = 1; j <= b.Count; j++)
                d[i, j] = a[i - 1] == b[j - 1] ? d[i - 1, j - 1] + 1 : Math.Max(d[i - 1, j], d[i, j - 1]);
        return d[a.Count, b.Count];
    }

    private static int Distance(string a, string b)
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1]; cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = cur;
        }
        return prev[b.Length];
    }
}
