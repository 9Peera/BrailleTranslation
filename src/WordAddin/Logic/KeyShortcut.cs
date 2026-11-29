#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Keyboard shortcuts written as "Ctrl+Alt+Shift+P" (no Windows Forms types, so the tests can use it).</summary>
    public static class KeyShortcut
    {
        [Flags] public enum Mods { None = 0, Ctrl = 1, Alt = 2, Shift = 4 }

        /// <summary>Parses "Ctrl+Alt+P", "Ctrl+Shift+F9"… Needs Ctrl or Alt, or a function key. Key = virtual-key code.</summary>
        public static bool TryParse(string text, out Mods mods, out int key)
        {
            mods = Mods.None; key = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var raw in text.Split('+').Select(x => x.Trim()))
            {
                var p = raw.ToUpperInvariant();
                if (p == "CTRL" || p == "CONTROL") mods |= Mods.Ctrl;
                else if (p == "ALT") mods |= Mods.Alt;
                else if (p == "SHIFT") mods |= Mods.Shift;
                else if (key != 0) return false;
                else if (p.Length == 1 && ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= '0' && p[0] <= '9'))) key = p[0];
                else if (p.Length >= 2 && p[0] == 'F' && int.TryParse(p.Substring(1), out var f) && f >= 1 && f <= 24) key = 0x70 + f - 1;
                else return false;
            }
            if (key == 0) return false;
            bool function = key >= 0x70 && key <= 0x87;
            return function || (mods & (Mods.Ctrl | Mods.Alt)) != 0;
        }

        public static string Format(Mods mods, int key)
        {
            var parts = new List<string>();
            if ((mods & Mods.Ctrl) != 0) parts.Add("Ctrl");
            if ((mods & Mods.Alt) != 0) parts.Add("Alt");
            if ((mods & Mods.Shift) != 0) parts.Add("Shift");
            parts.Add(key >= 0x70 && key <= 0x87 ? "F" + (key - 0x70 + 1) : ((char)key).ToString());
            return string.Join("+", parts);
        }

        /// <summary>The marker text for a print page reference, e.g. "[[หน้า 12]]".</summary>
        public static string PrintPageMarker(string label) { return "[[หน้า " + label.Trim() + "]]"; }

        /// <summary>The page after the last [[หน้า n]] marker before <paramref name="upTo"/> in the text ("1" if none or not a number).</summary>
        public static string NextPrintPage(string text, int upTo)
        {
            if (string.IsNullOrEmpty(text)) return "1";
            var before = text.Substring(0, Math.Max(0, Math.Min(upTo, text.Length)));
            var ms = System.Text.RegularExpressions.Regex.Matches(before, @"\[\[\s*(?:หน้าตาดี|หน้าอ้างอิงตาดี|หน้า|page|p)\s*([^\]\s]{1,12})\s*\]\]",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (ms.Count == 0) return "1";
            var last = ms[ms.Count - 1].Groups[1].Value;
            var digits = new string(last.Select(c => c >= '๐' && c <= '๙' ? (char)('0' + (c - '๐')) : c).ToArray());
            return int.TryParse(digits, out var n) ? (n + 1).ToString() : last;
        }
    }
}
