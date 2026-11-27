namespace ThaiBraille.Core.Text;

public static class ThaiChars
{
    public const char Zwsp = '​';
    public const char SaraAm = 'ำ';
    public const char SaraAa = 'า';
    public const char Nikhahit = 'ํ';
    public const char SaraE = 'เ';
    public const char SaraAe = 'แ';
    public const char Thanthakhat = '์';

    public static bool IsThai(char c) => c >= 'ก' && c <= '๛';
    public static bool IsConsonant(char c) => c >= 'ก' && c <= 'ฮ';
    public static bool IsThaiDigit(char c) => c >= '๐' && c <= '๙';
    /// <summary>Thai characters that belong inside words (letters, vowels, marks, ฯ, ๆ), not digits or signs like ๏.</summary>
    public static bool IsThaiLetter(char c) => (c >= 'ก' && c <= '๎') && c != '฿';
    public static bool IsLeadingVowel(char c) => c >= 'เ' && c <= 'ไ';
    public static bool IsFollowingVowel(char c) => c is 'ะ' or 'า' or 'ำ' or 'ๅ';
    public static bool IsToneMark(char c) => c >= '่' && c <= '๋';
    public static bool IsAboveVowel(char c) => c is 'ั' or (>= 'ิ' and <= 'ื') or '็';
    /// <summary>Non-spacing marks: above/below vowels, tone marks, thanthakhat, nikhahit, yamakkan, phinthu.</summary>
    public static bool IsCombining(char c) => c is 'ั' or (>= 'ิ' and <= 'ฺ') or (>= '็' and <= '๎');

    /// <summary>
    /// True when a break between text[i-1] and text[i] would never split a Thai character cluster.
    /// Conservative cluster rules: no break before a combining mark or following vowel, none after a
    /// leading vowel, and none before a consonant silenced by thanthakhat (it belongs to the previous syllable).
    /// </summary>
    public static bool IsClusterBoundary(string text, int i)
    {
        if (i <= 0 || i >= text.Length) return true;
        char c = text[i], p = text[i - 1];
        if (!IsThai(c) || !IsThai(p)) return true;
        if (IsCombining(c) || IsFollowingVowel(c)) return false;
        if (IsLeadingVowel(p)) return false;
        if (IsConsonant(c))
        {
            // consonant (+ optional mark) + thanthakhat is silent: keep with previous cluster
            if (i + 1 < text.Length && text[i + 1] == Thanthakhat) return false;
            if (i + 2 < text.Length && IsCombining(text[i + 1]) && text[i + 2] == Thanthakhat) return false;
        }
        return true;
    }
}
