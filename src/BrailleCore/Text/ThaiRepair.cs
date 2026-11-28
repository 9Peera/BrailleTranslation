using System.Text;
using ThaiBraille.Core.Segmentation;

namespace ThaiBraille.Core.Text;

/// <summary>
/// Repairs Thai text that came from OCR or PDF extraction: floating vowels and tone marks (ตัวอักษรลอย) and
/// spaces that split words. Authored text (HTML, DOCX, typing) is not passed through this.
///
/// Spaces are of two kinds:
///   uncertain — a single space from Tesseract, a gap the PDF layout guessed (U+2009 marks it on the way in):
///               removed when the best dictionary segmentation of the joined text puts a word across it
///               (ประ ดิษฐ์ → ประดิษฐ์, but ไม่ ได้ stays: the best split of ไม่ได้ is still ไม่|ได้).
///   certain   — a space in the source, a wide OCR gap (U+2002 marks it): removed only when joining turns
///               unknown fragments into dictionary words (สำห รับ → สำหรับ).
/// Floating marks:
///   - a space before a vowel or mark that cannot begin a syllable is removed (เห็ น → เห็น, ก ั → กั);
///   - a space after a leading vowel is removed (เ ป็น → เป็น);
///   - marks written before their consonant are moved after it (เ่ก → เก่);
///   - marks with no consonant to sit on (line start, after a space with nothing Thai before, after Latin) are dropped.
/// </summary>
public sealed class ThaiRepair
{
    public const char Uncertain = ' ';
    public const char Certain = ' ';

    private readonly MaximalMatcher _words;
    private readonly WordTrie _dict;

    public ThaiRepair(ThaiSegmenter segmenter) { _dict = segmenter.Words; _words = new MaximalMatcher(segmenter.Words); }

    public sealed record Result(string Text, int SpacesRemoved, int MarksMoved, int MarksDropped);

    /// <param name="singleSpacesUncertain">true for OCR text: plain single spaces are treated as uncertain.</param>
    /// <param name="keepUncertainAtWordBoundary">false (OCR from word boxes, PDF run gaps): an uncertain gap is not a
    /// space even between two words — measured real Thai spaces are wider. true: keep it where a word ends.</param>
    public Result Repair(string text, bool singleSpacesUncertain, bool keepUncertainAtWordBoundary = true)
    {
        int removed = 0, moved = 0, dropped = 0;
        var outLines = new List<string>();
        foreach (var rawLine in text.Replace("\r", "").Split('\n'))
        {
            var line = Marks(rawLine, ref moved, ref dropped, ref removed);
            line = ThaiNormalizer.Normalize(line).Text.Replace("​", "");
            line = Spaces(line, singleSpacesUncertain, keepUncertainAtWordBoundary, ref removed);
            outLines.Add(line);
        }
        return new Result(string.Join("\n", outLines), removed, moved, dropped);
    }

    private static bool IsSpace(char c) => c == ' ' || c == Uncertain || c == Certain || c == ' ' || c == '\t';
    private static bool NoSyllableStart(char c) => ThaiChars.IsCombining(c) || ThaiChars.IsFollowingVowel(c);

    // ------------------------------------------------------------------ floating marks

    private static string Marks(string s, ref int moved, ref int dropped, ref int removed)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (IsSpace(c))
            {
                // run of spaces followed by a mark/following vowel: attach it to the Thai letter before the spaces
                int j = i; while (j < s.Length && IsSpace(s[j])) j++;
                if (j < s.Length && NoSyllableStart(s[j]) && sb.Length > 0 && ThaiChars.IsThaiLetter(sb[sb.Length - 1]))
                { removed += j - i; i = j - 1; continue; }
                // leading vowel, spaces, consonant: เ ป็น → เป็น
                if (j < s.Length && ThaiChars.IsConsonant(s[j]) && sb.Length > 0 && ThaiChars.IsLeadingVowel(sb[sb.Length - 1]))
                { removed += j - i; i = j - 1; continue; }
                sb.Append(c);
                continue;
            }
            if (ThaiChars.IsCombining(c))
            {
                char prev = sb.Length > 0 ? sb[sb.Length - 1] : '\0';
                // written between a leading vowel and its consonant: เ่ก → เก่
                if (ThaiChars.IsLeadingVowel(prev) && i + 1 < s.Length)
                {
                    int k = i; var marks = new StringBuilder();
                    while (k < s.Length && ThaiChars.IsCombining(s[k])) marks.Append(s[k++]);
                    if (k < s.Length && ThaiChars.IsConsonant(s[k]))
                    {
                        sb.Append(s[k]);
                        sb.Append(marks);
                        moved += marks.Length;
                        i = k;
                        continue;
                    }
                }
                if (!ThaiChars.IsThaiLetter(prev) || ThaiChars.IsLeadingVowel(prev))
                {
                    dropped++;   // floating mark with nothing to sit on
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ spaces

    private sealed class Gap { public bool Uncertain, ThaiBoth, Join; }

    private string Spaces(string s, bool singleUncertain, bool keepAtBoundary, ref int removed)
    {
        // tokens separated by space runs; each gap remembers whether it is uncertain
        var parts = new List<string>(); var gaps = new List<Gap>();
        int i = 0; var cur = new StringBuilder();
        while (i < s.Length)
        {
            if (!IsSpace(s[i])) { cur.Append(s[i++]); continue; }
            int j = i; while (j < s.Length && IsSpace(s[j])) j++;
            var raw = s.Substring(i, j - i);
            bool uncertain = raw.All(ch => ch == Uncertain) || (singleUncertain && raw == " ");
            parts.Add(cur.ToString()); cur.Clear();
            gaps.Add(new Gap { Uncertain = uncertain });
            i = j;
        }
        parts.Add(cur.ToString());
        for (int g = 0; g < gaps.Count; g++)
        {
            var a = parts[g]; var b = parts[g + 1];
            gaps[g].ThaiBoth = a.Length > 0 && b.Length > 0 && ThaiChars.IsThaiLetter(a[^1]) && ThaiChars.IsThaiLetter(b[0])
                && !ThaiChars.IsThaiDigit(a[^1]) && !ThaiChars.IsThaiDigit(b[0]) && a[^1] != 'ๆ' && a[^1] != 'ฯ' && b[0] != 'ๆ' && b[0] != 'ฯ';
        }

        // Certain gaps: join only when that turns unknown fragments into words (สำห รับ → สำหรับ).
        for (int g = 0; g < gaps.Count; g++)
            if (gaps[g].ThaiBoth && !gaps[g].Uncertain) gaps[g].Join = Reduces(LastThaiRun(parts[g]), FirstThaiRun(parts[g + 1]));

        // Uncertain gaps: one decision for the whole chain of tokens they connect. A gap stays only where the
        // best segmentation of the joined chain has a word boundary (ประ ดิษฐ์ โด ยหลุยส์ → ประดิษฐ์|โดย|หลุยส์).
        for (int g = 0; g < gaps.Count;)
        {
            if (!(gaps[g].ThaiBoth && gaps[g].Uncertain)) { g++; continue; }
            int h = g; while (h < gaps.Count && gaps[h].ThaiBoth && gaps[h].Uncertain) h++;
            var concat = new StringBuilder(); var at = new List<int>();
            for (int k = g; k <= h; k++)
            {
                var piece = k == g ? LastThaiRun(parts[k]) : k == h ? FirstThaiRun(parts[k]) : parts[k];
                if (k > g) at.Add(concat.Length);
                concat.Append(piece);
            }
            var joined = concat.ToString();
            var cuts = new HashSet<int>(_words.Match(joined, 0, joined.Length, out _));
            for (int k = g; k < h; k++) gaps[k].Join = !keepAtBoundary || !cuts.Contains(at[k - g]);
            g = h;
        }

        var sb = new StringBuilder(parts[0]);
        for (int g = 0; g < gaps.Count; g++)
        {
            if (gaps[g].Join) removed++; else sb.Append(' ');
            sb.Append(parts[g + 1]);
        }
        return sb.ToString().Trim();
    }

    private static string LastThaiRun(string a) { int k = a.Length; while (k > 0 && ThaiChars.IsThaiLetter(a[k - 1])) k--; return a.Substring(k); }
    private static string FirstThaiRun(string b) { int k = 0; while (k < b.Length && ThaiChars.IsThaiLetter(b[k])) k++; return b.Substring(0, k); }

    private bool Reduces(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0) return false;
        _words.Match(left, 0, left.Length, out var ul);
        _words.Match(right, 0, right.Length, out var ur);
        _words.Match(left + right, 0, left.Length + right.Length, out var uj);
        return uj < ul + ur;
    }
}
