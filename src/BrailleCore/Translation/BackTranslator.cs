using System.Text;
using System.Text.RegularExpressions;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;

namespace ThaiBraille.Core.Translation;

/// <summary>
/// Braille → Thai print. liblouis' Thai grade 1/2 tables are forward-only, so this decoder uses the forward
/// translator as its oracle: every dictionary word, syllable, table contraction and character is translated once
/// with the chosen table, and a braille string is decoded by dynamic programming over those cell sequences
/// (fewest units, dictionary words preferred). Numbers (⠼, Thai digits \u2820⠼) are read directly; cells no unit covers
/// fall back to liblouis' grade 0 back-translation. Thai text is then normalized.
/// </summary>
public sealed class BackTranslator
{
    private sealed class Node { public Dictionary<char, Node>? Next; public string? Text; public int Cost = int.MaxValue; }

    private readonly Node _root = new();
    private readonly string _table;
    private readonly string _g0;
    private readonly char _numberSign;
    private readonly Dictionary<char, char> _digits = new();
    private static readonly Dictionary<string, BackTranslator> Cache = new();

    public string Table => _table;
    public int Entries { get; private set; }
    private readonly bool _plain;

    public static BackTranslator For(string table, ThaiSegmenter seg)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(table, out var b)) Cache[table] = b = new BackTranslator(table, seg);
            return b;
        }
    }

    private BackTranslator(string table, ThaiSegmenter seg)
    {
        _table = BrailleEngine.ResolveTable(table);
        _plain = !TableCatalog.IsThai(table);
        if (_plain) return;      // another language: liblouis back-translation, line by line
        _g0 = BrailleEngine.ResolveTable("th-g0.utb");
        var digits = Louis.Translate(_table, "0123456789").Cells;
        _numberSign = digits[0];
        for (int d = 0; d < 10 && d + 1 < digits.Length; d++) _digits[digits[d + 1]] = (char)('0' + d);

        // standard letter cells a–z (the same in every table; grade 2 adds a letter sign before single letters)
        int[] letterDots = { 0x01, 0x03, 0x09, 0x19, 0x11, 0x0B, 0x1B, 0x13, 0x0A, 0x1A, 0x05, 0x07, 0x0D, 0x1D, 0x15, 0x0F, 0x1F, 0x17, 0x0E, 0x1E, 0x25, 0x27, 0x3A, 0x2D, 0x3D, 0x35 };
        for (int k = 0; k < 26; k++) _latin[(char)(0x2800 + letterDots[k])] = (char)('a' + k);
        _contracted = TableCatalog.SplitThai(table) is var (g, e) ? g == "g2" || e.EndsWith("g2", StringComparison.Ordinal)
            : table.EndsWith(".ctb", StringComparison.OrdinalIgnoreCase);
        if (_contracted)
        {
            _sepCells = Louis.Translate(_table, Sep).Cells;
            _sepCells2 = Louis.Translate(_table, Sep + Sep).Cells;
        }

        var cachePath = CachePath(table);
        if (cachePath != null && TryLoad(cachePath)) return;

        // costs: lower is preferred; a word beats the syllables or letters that spell it
        foreach (var c in TableContractions(table)) Add(c, 6);
        foreach (var w in File.ReadLines(DataPaths.Dict("words_th.txt"))) Add(w.Trim(), 10);
        var extra = DataPaths.Dict("words_extra_th.txt");
        if (File.Exists(extra)) foreach (var w in File.ReadLines(extra)) if (!w.StartsWith('#')) Add(w.Trim(), 9);
        foreach (var s in File.ReadLines(DataPaths.Dict("syllables_th.txt"))) Add(s.Trim(), 24);
        for (char ch = 'ก'; ch <= '๛'; ch++) if (!char.IsDigit(ch)) Add(ch.ToString(), 60);
        for (char ch = '!'; ch <= '~'; ch++) if (!char.IsDigit(ch)) Add(ch.ToString(), char.IsLetter(ch) ? 80 : 50);
        foreach (var p in new[] { "ๆ", " ๆ", "ฯ", "ฯลฯ", "...", "“", "”", "‘", "’", "–", "—" }) Add(p, 40);
        // punctuation after Thai is written differently (",": ⠂ alone, ⠸⠂ after Thai): add those forms too
        var ko = Louis.Translate(_table, "ก").Cells;
        foreach (var p in "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~".Select(ch => ch.ToString()).Concat(new[] { "ๆ", "ฯ", "“", "”" }))
        {
            string ctx;
            try { ctx = Louis.Translate(_table, "ก" + p).Cells; } catch { continue; }
            if (ctx.StartsWith(ko, StringComparison.Ordinal) && ctx.Length > ko.Length) Insert(ctx.Substring(ko.Length), p, 45);
            try { ctx = Louis.Translate(_table, p + "ก").Cells; } catch { continue; }
            if (ctx.EndsWith(ko, StringComparison.Ordinal) && ctx.Length > ko.Length) Insert(ctx.Substring(0, ctx.Length - ko.Length), p, 45);
        }
        if (cachePath != null) Save(cachePath);
    }

    // ------------------------------------------------------------------ index cache (grade 2 takes ~15 s to build)

    private const int CacheVersion = 2;
    private readonly List<(string Cells, string Text, int Cost)> _entries = new();

    private static string? CachePath(string table)
    {
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var key = new StringBuilder($"{CacheVersion}|{Louis.Version}|{table}|");
            foreach (var f in new[] { DataPaths.Table(table), DataPaths.Dict("words_th.txt"), DataPaths.Dict("words_extra_th.txt"), DataPaths.Dict("syllables_th.txt") })
                if (File.Exists(f)) key.Append(new FileInfo(f).Length).Append('|').Append(File.GetLastWriteTimeUtc(f).Ticks).Append('|');
            foreach (var inc in Directory.GetFiles(DataPaths.Tables, "th-*")) key.Append(Path.GetFileName(inc)).Append(new FileInfo(inc).Length).Append('|');
            var hash = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(key.ToString()))).Substring(0, 16).ToLowerInvariant();
            var dir = Path.Combine(Path.GetDirectoryName(Import.Ocr.OcrUpdater.Root)!, "cache");
            return Path.Combine(dir, $"back-{Path.GetFileNameWithoutExtension(table)}-{hash}.tsv");
        }
        catch { return null; }
    }

    private bool TryLoad(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                var f = line.Split('\t');
                if (f.Length == 3) { Insert(f[0], f[1], int.Parse(f[2])); Entries++; }
            }
            return Entries > 1000;
        }
        catch { return false; }
    }

    private void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllLines(tmp, _entries.Where(e => e.Text.IndexOf('\t') < 0 && e.Text.IndexOf('\n') < 0).Select(e => $"{e.Cells}\t{e.Text}\t{e.Cost}"), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    /// <summary>Thai strings named in the table's rules (contractions), decoded from \xHHHH escapes.</summary>
    private static IEnumerable<string> TableContractions(string table)
    {
        var path = DataPaths.Table(table);
        if (!File.Exists(path)) yield break;
        foreach (var line in File.ReadLines(path))
        {
            var code = line.Split('#')[0];
            foreach (Match m in Regex.Matches(code, @"(?:\\x[0-9a-fA-F]{4})+"))
            {
                var s = Regex.Replace(m.Value, @"\\x([0-9a-fA-F]{4})", x => ((char)Convert.ToInt32(x.Groups[1].Value, 16)).ToString());
                if (s.Length >= 2) yield return s;
            }
        }
    }

    private readonly Dictionary<char, char> _latin = new();
    private readonly bool _contracted;
    // Contracted braille depends on where a word stands (start, middle, end of a run): words are also translated
    // between neutral separator syllables and the separator's cells cut off again.
    private const string Sep = "ฮะ";
    private string _sepCells = "", _sepCells2 = "";

    private void Add(string text, int cost)
    {
        if (text.Length == 0) return;
        string cells;
        try { cells = Louis.Translate(_table, text).Cells; } catch { return; }
        if (cells.Length == 0) return;
        Insert(cells, text, cost);
        if (!_contracted || text.Length < 2) return;
        foreach (var (before, after) in new[] { (Sep, ""), ("", Sep), (Sep, Sep) })
        {
            string ctx;
            try { ctx = Louis.Translate(_table, before + text + after).Cells; } catch { continue; }
            string pre = before.Length > 0 ? _sepCells : "", post = after.Length > 0 ? _sepCells : "";
            if (!ctx.StartsWith(pre, StringComparison.Ordinal) || !ctx.EndsWith(post, StringComparison.Ordinal) || ctx.Length <= pre.Length + post.Length) continue;
            var mid = ctx.Substring(pre.Length, ctx.Length - pre.Length - post.Length);
            if (mid != cells) Insert(mid, text, cost + 1);
        }
    }

    private void Insert(string cells, string text, int cost)
    {
        _entries.Add((cells, text, cost));
        var n = _root;
        foreach (var c in cells)
        {
            n.Next ??= new Dictionary<char, Node>();
            if (!n.Next.TryGetValue(c, out var nx)) n.Next[c] = nx = new Node();
            n = nx;
        }
        if (cost < n.Cost || cost == n.Cost && text.Length < (n.Text?.Length ?? int.MaxValue)) { n.Text = text; n.Cost = cost; }
        Entries++;
    }

    /// <summary>Decodes Unicode braille (blank cell \u2800 or space = word space; newlines kept).</summary>
    public string Decode(string cells)
    {
        if (_plain)
            return string.Join("\n", cells.Replace("\r", "").Split('\n').Select(l =>
            {
                if (l.Trim('\u2800', ' ').Length == 0) return "";
                try { return Louis.BackTranslate(_table, l); } catch { return l; }
            }));
        var lines = cells.Replace("\r", "").Split('\n');
        return string.Join("\n", lines.Select(DecodeLine));
    }

    private string DecodeLine(string cells)
    {
        // blank cells are decoded with the rest: grade 2 contractions carry their own blank markers (\u2800⠎⠍⠍\u2800 สม่ำเสมอ)
        var text = DecodeChunk(cells.Replace(' ', '\u2800'));
        text = Regex.Replace(text, " {2,}", " ");
        return ThaiNormalizer.Normalize(text.Trim()).Text.Replace("\u200B", "");
    }

    private string DecodeChunk(string c)
    {
        int n = c.Length;
        var cost = new long[n + 1]; var back = new int[n + 1]; var text = new string?[n + 1];
        for (int i = 1; i <= n; i++) cost[i] = long.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (cost[i] == long.MaxValue) continue;
            // numbers: [\u2820]⠼ digits…
            int j = i; bool thaiDigits = false;
            if (j + 1 < n && c[j] == '\u2820' && c[j + 1] == _numberSign) { thaiDigits = true; j++; }
            if (j < n && c[j] == _numberSign)
            {
                int k = j + 1; var digits = new StringBuilder();
                while (k < n && (_digits.ContainsKey(c[k]) || (c[k] == '\u2832' || c[k] == '\u2802') && k + 1 < n && _digits.ContainsKey(c[k + 1]) && digits.Length > 0))
                {
                    digits.Append(_digits.TryGetValue(c[k], out var d) ? (thaiDigits ? (char)('๐' + (d - '0')) : d) : c[k] == '\u2832' ? '.' : ',');
                    k++;
                }
                if (digits.Length > 0) Relax(i, k, 5, digits.ToString());
            }
            // Latin capitals: \u2820\u2820 word in capitals, \u2820 one capital
            if (c[i] == '\u2820' && i + 1 < n)
            {
                bool word = c[i + 1] == '\u2820';
                int k = i + (word ? 2 : 1); var letters = new StringBuilder();
                while (k < n && _latin.TryGetValue(c[k], out var ch) && (word || letters.Length == 0)) { letters.Append(char.ToUpperInvariant(ch)); k++; }
                if (letters.Length > 0) Relax(i, k, 30 + 20 * letters.Length, letters.ToString());
            }
            // dictionary units
            var node = _root;
            for (int k = i; k < n; k++)
            {
                if (node.Next == null || !node.Next.TryGetValue(c[k], out node)) break;
                if (node.Text != null) Relax(i, k + 1, node.Cost, node.Text);
            }
            if (c[i] == '\u2800') Relax(i, i + 1, 2, " ");
            // nothing covers this cell: grade 0 back-translation of the single cell
            if (cost[i + 1] == long.MaxValue)
            {
                string t;
                try { t = Louis.BackTranslate(_g0, c[i].ToString()); } catch { t = "�"; }
                Relax(i, i + 1, 400, t.Length == 0 ? "�" : t);
            }
        }

        void Relax(int from, int to, int unitCost, string t)
        {
            long cc = cost[from] + unitCost;
            if (cc < cost[to]) { cost[to] = cc; back[to] = from; text[to] = t; }
        }

        var parts = new List<string>();
        for (int p = n; p > 0; p = back[p]) parts.Add(text[p]!);
        parts.Reverse();
        return string.Concat(parts);
    }
}
