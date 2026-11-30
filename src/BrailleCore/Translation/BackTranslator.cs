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
        if (cachePath == null || !TryLoad(cachePath)) BuildThai(table, cachePath);
        BuildEnglish(table);
    }

    private void BuildThai(string table, string? cachePath)
    {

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

    // ------------------------------------------------------------------ English inside Thai braille

    // Thai braille has no sign for "English starts here", and English letters use cells that are also Thai letters
    // (⠞⠓⠑ = "the" or "ถหัว"). Each word is therefore read both ways and the reading that makes words is chosen:
    // English words come from the English word list (data/dict/words_en.txt), translated with the same table, so
    // the chosen English code (UEB or EBAE, grade 1 or 2) is followed. Switching language costs extra, so a lone
    // short word does not jump to English, while English phrases stay English.
    private readonly Node _english = new();
    private string? _englishTable;
    private bool _hasEnglish;

    /// <summary>Cost of switching between Thai and English inside a line (tuned with tbs backtest).</summary>
    public static int SwitchCost { get; set; } = 14;
    /// <summary>Two readings of a word closer than this are reported for checking.</summary>
    public const int ReviewMargin = 24;

    private void BuildEnglish(string table)
    {
        var split = TableCatalog.SplitThai(table);
        if (split is null) return;
        _englishTable = BrailleEngine.ResolveTable(TableCatalog.English.First(e => e.Key == split.Value.English).File);
        var words = DataPaths.Dict("words_en.txt");
        if (!File.Exists(words)) return;
        var cache = EnglishCachePath(table, words);
        if (cache != null && File.Exists(cache))
        {
            try
            {
                foreach (var line in File.ReadLines(cache, Encoding.UTF8))
                {
                    var f = line.Split('\t');
                    if (f.Length == 3) InsertEnglish(f[0], f[1], int.Parse(f[2]));
                }
                _hasEnglish = true;
                JoinCells(split.Value.English);
                return;
            }
            catch { }
        }
        var entries = new List<string>();
        int cost = 10;
        foreach (var raw in File.ReadLines(words))
        {
            var w = raw.Trim();
            if (w.StartsWith("#size ", StringComparison.Ordinal)) { cost = int.TryParse(w[6..], out var size) && size > 35 ? 14 : 10; continue; }
            if (w.Length == 0 || w[0] == '#') continue;
            string cells;
            try { cells = Louis.Translate(_table, w).Cells; } catch { continue; }
            if (cells.Length == 0 || cells.IndexOf('⠀') >= 0) continue;
            InsertEnglish(cells, w, cost);
            entries.Add($"{cells}\t{w}\t{cost}");
        }
        _hasEnglish = true;
        JoinCells(split.Value.English);
        if (cache != null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                File.WriteAllLines(cache + ".tmp", entries, Encoding.UTF8);
                File.Move(cache + ".tmp", cache, overwrite: true);
            }
            catch { }
        }
    }

    // Capital signs of the English code: ⠠ (UEB, EBAE) or ⠸ (computer braille); a whole word in capitals ⠠⠠ / ⠸⠜.
    private string _cap = "⠠", _capsWord = "⠠⠠";

    private void JoinCells(string english)
    {
        try
        {
            string Diff(string a, string b)
            {
                var ca = Louis.Translate(_table, a).Cells; var cb = Louis.Translate(_table, b).Cells;
                return ca.Length > cb.Length && ca.EndsWith(cb, StringComparison.Ordinal) ? ca[..^cb.Length] : "";
            }
            var cap = Diff("Kmx", "kmx"); if (cap.Length > 0) _cap = cap;
            var caps = Diff("KMX", "kmx"); if (caps.Length > 0) _capsWord = caps;
        }
        catch { }
        if (!english.StartsWith("ebae", StringComparison.Ordinal)) return;
        try
        {
            var next = Louis.Translate(_table, "kmx").Cells;
            foreach (var w in JoinWords)
            {
                var both = Louis.Translate(_table, w + " kmx").Cells;
                if (!both.EndsWith(next, StringComparison.Ordinal)) continue;
                var cl = both[..^next.Length];
                if (cl.Length > 0 && cl.IndexOf('\u2800') < 0) _joinCells[cl] = w;
            }
        }
        catch { }
    }

    private static string? EnglishCachePath(string table, string words)
    {
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var key = $"{CacheVersion}|{Louis.Version}|{table}|{new FileInfo(words).Length}|{File.GetLastWriteTimeUtc(words).Ticks}|{new FileInfo(DataPaths.Table(table)).Length}";
            var hash = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Substring(0, 16).ToLowerInvariant();
            var dir = Path.Combine(Path.GetDirectoryName(Import.Ocr.OcrUpdater.Root)!, "cache");
            return Path.Combine(dir, $"back-en-{Path.GetFileNameWithoutExtension(table)}-{hash}.tsv");
        }
        catch { return null; }
    }

    private void InsertEnglish(string cells, string text, int cost)
    {
        var n = _english;
        foreach (var c in cells)
        {
            n.Next ??= new Dictionary<char, Node>();
            if (!n.Next.TryGetValue(c, out var nx)) n.Next[c] = nx = new Node();
            n = nx;
        }
        if (cost < n.Cost) { n.Text = text; n.Cost = cost; }
    }

    // ------------------------------------------------------------------ decoding

    /// <summary>A word read one way that could also be read the other way (Thai ↔ English).</summary>
    public sealed record Review(string Cells, string Text, string Alternative, bool English);

    /// <summary>Decoded text with the words worth checking.</summary>
    public sealed record Result(string Text, IReadOnlyList<Review> Reviews);

    /// <summary>Decodes Unicode braille (blank cell ⠀ or space = word space; newlines kept).</summary>
    public string Decode(string cells) => DecodeDetailed(cells).Text;

    /// <param name="rules">Remembered readings: braille cells of a word → its print text (corrections made while
    /// checking a back-translation). They win over everything else.</param>
    public Result DecodeDetailed(string cells, IReadOnlyDictionary<string, string>? rules = null)
    {
        if (_plain)
            return new Result(string.Join("\n", cells.Replace("\r", "").Split('\n').Select(l =>
            {
                if (l.Trim('⠀', ' ').Length == 0) return "";
                try { return Louis.BackTranslate(_table, l); } catch { return l; }
            })), Array.Empty<Review>());
        var reviews = new List<Review>();
        var ruleTrie = RuleTrie(rules);
        var lines = cells.Replace("\r", "").Split('\n');
        return new Result(string.Join("\n", lines.Select(l => DecodeLine(l, ruleTrie, reviews))), reviews);
    }

    private static Node? RuleTrie(IReadOnlyDictionary<string, string>? rules)
    {
        if (rules is null || rules.Count == 0) return null;
        var root = new Node();
        foreach (var (cells, text) in rules)
        {
            var c = cells.Trim('⠀', ' ');
            if (c.Length == 0 || text.Length == 0) continue;
            var n = root;
            foreach (var ch in c)
            {
                n.Next ??= new Dictionary<char, Node>();
                if (!n.Next.TryGetValue(ch, out var nx)) n.Next[ch] = nx = new Node();
                n = nx;
            }
            n.Text = text; n.Cost = 1;
        }
        return root;
    }

    private string DecodeLine(string cells, Node? rules, List<Review> reviews)
    {
        // blank cells are decoded with the rest: grade 2 contractions carry their own blank markers (⠀⠎⠍⠍⠀ สม่ำเสมอ)
        var c = cells.Replace(' ', '⠀');
        var units = Lattice(c, rules, thai: true, english: _hasEnglish);
        if (_hasEnglish) FindReviews(c, units, reviews);
        var text = string.Concat(units.Select(u => u.Text));
        text = Regex.Replace(text, " {2,}", " ");
        return ThaiNormalizer.Normalize(text.Trim()).Text.Replace("​", "");
    }

    /// <summary>One decoded unit: cells [From, To), its text, cost, and language (0 Thai, 1 English, -1 either).</summary>
    private readonly record struct Unit(int From, int To, string Text, int Cost, int Lang);

    private static bool IsBlank(char ch) => ch == '⠀';

    // Cells that can follow an English word directly: punctuation in UEB/EBAE (, . ; : ! ? ' ” ) and indicators.
    private const string AfterWord = "⠂⠲⠆⠒⠖⠦⠴⠄⠐⠠⠸⠜⠨⠤";

    private bool WordEnd(string c, int k) => k == c.Length || IsBlank(c[k]) || AfterWord.IndexOf(c[k]) >= 0;

    private bool WordStart(string c, int i) => i == 0 || IsBlank(c[i - 1]) || c[i - 1] is '⠦' or '⠶' or '⠣' || AfterJoin(c, i);

    // EBAE (and older English braille) writes "and", "for", "of", "the", "with", "a" against the next word: ⠯⠮ = "and the".
    private static readonly string[] JoinWords = { "and", "for", "of", "the", "with", "a", "to", "into", "by" };
    private readonly Dictionary<string, string> _joinCells = new();   // cells written against the next word → word

    private bool AfterJoin(string c, int i)
    {
        foreach (var j in _joinCells.Keys)
            if (i >= j.Length && string.CompareOrdinal(c, i - j.Length, j, 0, j.Length) == 0) return true;
        return false;
    }

    /// <summary>
    /// Cheapest reading of <paramref name="c"/> (Viterbi over cells × language). Thai units come from the Thai index,
    /// English units from the English word list (whole words only, with capital signs) or liblouis' English
    /// back-translation of an unknown word; spaces, digits and punctuation keep the language they follow.
    /// </summary>
    private List<Unit> Lattice(string c, Node? rules, bool thai, bool english)
    {
        int n = c.Length;
        const long Inf = long.MaxValue / 4;
        var cost = new long[n + 1, 2];
        var from = new (int Pos, int Lang)[n + 1, 2];
        var unit = new Unit[n + 1, 2];
        for (int i = 0; i <= n; i++) { cost[i, 0] = Inf; cost[i, 1] = Inf; }
        cost[0, 0] = 0; cost[0, 1] = english && !thai ? 0 : english ? 4 : Inf;

        void Relax(int i, int s, Unit u)
        {
            int to = u.Lang < 0 ? s : u.Lang;
            long cc = cost[i, s] + u.Cost + (u.Lang >= 0 && u.Lang != s ? SwitchCost : 0);
            if (cc < cost[u.To, to]) { cost[u.To, to] = cc; from[u.To, to] = (i, s); unit[u.To, to] = u; }
        }

        for (int i = 0; i < n; i++)
            for (int s = 0; s < 2; s++)
            {
                if (cost[i, s] >= Inf) continue;
                if (IsBlank(c[i])) { Relax(i, s, new Unit(i, i + 1, " ", 2, -1)); }
                // remembered readings (whole words)
                if (rules != null && WordStart(c, i))
                {
                    var node = rules;
                    for (int k = i; k < n; k++)
                    {
                        if (node.Next == null || !node.Next.TryGetValue(c[k], out node)) break;
                        if (node.Text != null && WordEnd(c, k + 1))
                            Relax(i, s, new Unit(i, k + 1, node.Text, 0, IsThaiText(node.Text) ? 0 : HasLetter(node.Text) ? 1 : -1));
                    }
                }
                foreach (var u in NumberUnits(c, i)) Relax(i, s, u);
                if (thai) foreach (var u in ThaiUnits(c, i)) Relax(i, s, u);
                if (english && WordStart(c, i)) foreach (var u in EnglishUnits(c, i)) Relax(i, s, u);
                // nothing else covers this cell
                if (cost[i + 1, 0] >= Inf && cost[i + 1, 1] >= Inf)
                {
                    string t;
                    try { t = Louis.BackTranslate(_g0, c[i].ToString()); } catch { t = "�"; }
                    Relax(i, s, new Unit(i, i + 1, t.Length == 0 ? "�" : t, 400, -1));
                }
            }

        int end = cost[n, 0] <= cost[n, 1] ? 0 : 1;
        var units = new List<Unit>();
        for (int p = n, l = end; p > 0;)
        {
            var u = unit[p, l];
            units.Add(u);
            (p, l) = from[p, l];
        }
        units.Reverse();
        return units;
    }

    private IEnumerable<Unit> NumberUnits(string c, int i)
    {
        int n = c.Length, j = i; bool thaiDigits = false;
        if (j + 1 < n && c[j] == '⠠' && c[j + 1] == _numberSign) { thaiDigits = true; j++; }
        if (j < n && c[j] == _numberSign)
        {
            int k = j + 1; var digits = new StringBuilder();
            while (k < n && (_digits.ContainsKey(c[k]) || (c[k] == '⠲' || c[k] == '⠂') && k + 1 < n && _digits.ContainsKey(c[k + 1]) && digits.Length > 0))
            {
                digits.Append(_digits.TryGetValue(c[k], out var d) ? (thaiDigits ? (char)('๐' + (d - '0')) : d) : c[k] == '⠲' ? '.' : ',');
                k++;
            }
            if (digits.Length > 0) yield return new Unit(i, k, digits.ToString(), 5, -1);
        }
    }

    private IEnumerable<Unit> ThaiUnits(string c, int i)
    {
        int n = c.Length;
        // Latin capitals as Thai text writes them: ⠠⠠ word in capitals, ⠠ one capital
        if (c[i] == '⠠' && i + 1 < n)
        {
            bool word = c[i + 1] == '⠠';
            int k = i + (word ? 2 : 1); var letters = new StringBuilder();
            while (k < n && _latin.TryGetValue(c[k], out var ch) && (word || letters.Length == 0)) { letters.Append(char.ToUpperInvariant(ch)); k++; }
            if (letters.Length > 0) yield return new Unit(i, k, letters.ToString(), 30 + 20 * letters.Length, 0);
        }
        var node = _root;
        for (int k = i; k < n; k++)
        {
            if (node.Next == null || !node.Next.TryGetValue(c[k], out node)) break;
            if (node.Text != null) yield return new Unit(i, k + 1, node.Text, node.Cost, HasLetter(node.Text) ? 0 : -1);
        }
    }

    private IEnumerable<Unit> EnglishUnits(string c, int i)
    {
        int n = c.Length;
        // capital signs: word in capitals, capital first letter (the signs of the chosen English code)
        int caps = 0, k0 = i;
        if (string.CompareOrdinal(c, i, _capsWord, 0, _capsWord.Length) == 0 && i + _capsWord.Length < n) { caps = 2; k0 = i + _capsWord.Length; }
        else if (string.CompareOrdinal(c, i, _cap, 0, _cap.Length) == 0 && i + _cap.Length < n) { caps = 1; k0 = i + _cap.Length; }
        var node = _english;
        bool found = false;
        for (int k = k0; k < n; k++)
        {
            if (node.Next == null || !node.Next.TryGetValue(c[k], out node)) break;
            if (node.Text == null) continue;
            if (WordEnd(c, k + 1))
            {
                found = true;
                // a capital sign and a long word are English evidence (Thai readings of those cells are rarely one word)
                int bonus = (caps > 0 ? 3 : 0) + Math.Clamp(node.Text.Length - 4, 0, 5);
                yield return new Unit(i, k + 1, Case(node.Text, caps), Math.Max(1, node.Cost - bonus), 1);
            }
        }
        // EBAE: "and", "the", "to"… written against the next word (⠯⠮ "and the", ⠖⠽ "to you")
        foreach (var (jc, jw) in _joinCells)
            if (k0 + jc.Length < n && string.CompareOrdinal(c, k0, jc, 0, jc.Length) == 0 && !IsBlank(c[k0 + jc.Length]))
                yield return new Unit(i, k0 + jc.Length, Case(jw, caps) + " ", 18, 1);
        if (found || _englishTable is null) yield break;
        // a word that is not in the list (a name, a code): liblouis' English back-translation of the whole word
        int e = i;
        while (e < n && !IsBlank(c[e])) e++;
        if (e - i < 2 || e - i > 40) yield break;
        string t;
        try { t = Louis.BackTranslate(_englishTable, c[i..e]); } catch { yield break; }
        var m = Regex.Match(t, @"^([A-Za-z][A-Za-z'\-]*[A-Za-z]|[A-Za-z])([.,;:!?)”""']*)$");
        if (!m.Success) yield break;
        var word = m.Groups[1].Value;
        // a word needs a vowel; a code in capitals (BTS, GPS) does not
        bool acronym = caps == 2 && word.Length <= 6 && word.All(char.IsUpper);
        if (!acronym && !Regex.IsMatch(word, "[AEIOUYaeiouy]")) yield break;
        yield return new Unit(i, e, t, 30 + 6 * word.Length - (caps > 0 ? 6 : 0), 1);
    }

    private static string Case(string w, int caps) =>
        caps == 2 ? w.ToUpperInvariant() : caps == 1 ? char.ToUpperInvariant(w[0]) + w[1..] : w;

    private static bool IsThaiText(string t) => t.Any(ch => ch >= 'ก' && ch <= '๛');
    private static bool HasLetter(string t) => t.Any(char.IsLetter);

    /// <summary>
    /// For every word (cells between blanks): the cost of reading it all in Thai and all in English. When both readings
    /// exist and are close, the word is reported with the other reading, for the person checking to choose.
    /// </summary>
    private void FindReviews(string c, List<Unit> chosen, List<Review> reviews)
    {
        int i = 0, n = c.Length;
        while (i < n)
        {
            if (IsBlank(c[i])) { i++; continue; }
            int e = i;
            while (e < n && !IsBlank(c[e])) e++;
            var word = c[i..e];
            var inWord = chosen.Where(u => u.From >= i && u.To <= e).ToList();
            bool english = inWord.Any(u => u.Lang == 1);
            var th = Lattice(word, null, thai: true, english: false);
            var en = Lattice(word, null, thai: false, english: true);
            long thCost = th.Sum(u => (long)u.Cost), enCost = en.Sum(u => (long)u.Cost);
            bool enReal = en.Any(u => u.Lang == 1) && en.All(u => u.Cost < 400);
            if (enReal && Math.Abs(thCost - enCost) < ReviewMargin)
            {
                string Text(List<Unit> us) => ThaiNormalizer.Normalize(string.Concat(us.Select(u => u.Text)).Trim()).Text.Replace("​", "");
                var chosenText = Text(inWord);
                var alt = english ? Text(th) : Text(en);
                if (alt != chosenText && alt.Length > 0) reviews.Add(new Review(word, chosenText, alt, english));
            }
            i = e;
        }
    }
}
