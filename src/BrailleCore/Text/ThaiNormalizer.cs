using System.Text;

namespace ThaiBraille.Core.Text;

/// <summary>Normalized text plus a map from each normalized char to its index in the original text.</summary>
public sealed record NormalizedText(string Text, int[] SourceIndex, IReadOnlySet<int> HintBreaks, IReadOnlyList<string> Changes);

/// <summary>
/// Repairs common Thai encoding and typing problems before segmentation:
/// PDF private-use glyphs, decomposed sara am, mark order, doubled sara e, duplicate marks,
/// and invisible characters. Existing ZWSP characters are removed but kept as author break hints.
/// </summary>
public static class ThaiNormalizer
{
    // Reverse of HarfBuzz's Thai PUA shaping table (Windows F7xx and Mac F8xx glyph positions).
    private static readonly Dictionary<char, char> Pua = BuildPua();

    private static Dictionary<char, char> BuildPua()
    {
        var m = new Dictionary<char, char>();
        void Add(char u, char win, char mac) { m[win] = u; m[mac] = u; }
        // shift down
        Add('่', '', ''); Add('้', '', ''); Add('๊', '', '');
        Add('๋', '', ''); Add('์', '', ''); Add('ุ', '', '');
        Add('ู', '', ''); Add('ฺ', '', '');
        // shift down-left
        Add('่', '', ''); Add('้', '', ''); Add('๊', '', '');
        Add('๋', '', ''); Add('์', '', '');
        // shift left
        Add('่', '', ''); Add('้', '', ''); Add('๊', '', '');
        Add('๋', '', ''); Add('์', '', ''); Add('ั', '', '');
        Add('ิ', '', ''); Add('ี', '', ''); Add('ึ', '', '');
        Add('ื', '', ''); Add('็', '', ''); Add('ํ', '', '');
        // remove descender
        Add('ญ', '', ''); Add('ฐ', '', '');
        return m;
    }

    public static NormalizedText Normalize(string input)
    {
        var chars = new List<char>(input.Length);
        var map = new List<int>(input.Length);
        var hints = new HashSet<int>();
        var changes = new List<string>();
        int pua = 0, dropped = 0, am = 0, order = 0, dup = 0, ee = 0;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\r') { if (i + 1 < input.Length && input[i + 1] == '\n') continue; c = '\n'; }
            if (Pua.TryGetValue(c, out var fixedChar)) { c = fixedChar; pua++; }
            if (c == ThaiChars.Zwsp) { hints.Add(chars.Count); continue; }
            if (c is '­' or '‌' or '‍' or '⁠' or '﻿') { dropped++; continue; }

            // เ + เ  ->  แ
            if (c == ThaiChars.SaraE && chars.Count > 0 && chars[^1] == ThaiChars.SaraE)
            { chars[^1] = ThaiChars.SaraAe; ee++; continue; }

            // nikhahit (+ tone) + sara aa  ->  (tone) + sara am
            if (c == ThaiChars.Nikhahit)
            {
                int j = i + 1; char? tone = null;
                if (j < input.Length && ThaiChars.IsToneMark(input[j])) { tone = input[j]; j++; }
                if (j < input.Length && input[j] == ThaiChars.SaraAa)
                {
                    if (tone is char t) { chars.Add(t); map.Add(i + 1); }
                    chars.Add(ThaiChars.SaraAm); map.Add(i);
                    i = j; am++; continue;
                }
            }
            // sara am typed before its tone mark (นำ้)  ->  tone + sara am
            if (ThaiChars.IsToneMark(c) && chars.Count > 0 && chars[^1] == ThaiChars.SaraAm)
            {
                chars.Insert(chars.Count - 1, c); map.Insert(map.Count - 1, i); order++; continue;
            }
            // tone mark typed before an above vowel (ก่ี)  ->  vowel + tone
            if (ThaiChars.IsAboveVowel(c) && chars.Count > 0 && ThaiChars.IsToneMark(chars[^1]))
            {
                chars.Insert(chars.Count - 1, c); map.Insert(map.Count - 1, i); order++; continue;
            }
            // duplicated combining mark
            if (ThaiChars.IsCombining(c) && chars.Count > 0 && chars[^1] == c) { dup++; continue; }

            chars.Add(c); map.Add(i);
        }

        if (pua > 0) changes.Add($"pua:{pua}");
        if (dropped > 0) changes.Add($"invisible:{dropped}");
        if (am > 0) changes.Add($"sara-am:{am}");
        if (order > 0) changes.Add($"mark-order:{order}");
        if (dup > 0) changes.Add($"duplicate-mark:{dup}");
        if (ee > 0) changes.Add($"double-sara-e:{ee}");
        return new NormalizedText(new string(chars.ToArray()), map.ToArray(), hints, changes);
    }
}
