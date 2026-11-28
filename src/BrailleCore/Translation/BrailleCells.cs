using System.Text;

namespace ThaiBraille.Core.Translation;

/// <summary>Conversions between dot notation ("1245-136"), Unicode braille (⠛⠥) and six-key chords.</summary>
public static class BrailleCells
{
    public const char Blank = '⠀';

    public static bool IsCell(char c) => c >= '⠀' && c <= '⣿';

    /// <summary>"1245-136-0" → ⠛⠥⠀ (0 or empty group = blank cell). Accepts '-' or '/' or space as separators.</summary>
    public static string FromDots(string dots)
    {
        var sb = new StringBuilder();
        foreach (var group in dots.Split(new[] { '-', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int bits = 0;
            foreach (var d in group)
            {
                if (d == '0') continue;
                if (d < '1' || d > '8') throw new FormatException($"Invalid dot '{d}' in '{group}'");
                bits |= 1 << (d - '1');
            }
            sb.Append((char)(0x2800 + bits));
        }
        return sb.ToString();
    }

    /// <summary>⠛⠥ → "1245-136". Blank cells become "0".</summary>
    public static string ToDots(string cells)
    {
        var parts = new List<string>();
        foreach (var c in cells)
        {
            if (!IsCell(c)) throw new FormatException($"Not a braille cell: U+{(int)c:X4}");
            int bits = c - 0x2800;
            var sb = new StringBuilder();
            for (int d = 0; d < 8; d++) if ((bits & (1 << d)) != 0) sb.Append((char)('1' + d));
            parts.Add(sb.Length == 0 ? "0" : sb.ToString());
        }
        return string.Join("-", parts);
    }

    /// <summary>Accepts either Unicode braille or dot notation and returns Unicode braille.</summary>
    public static string Parse(string input)
    {
        input = input.Trim();
        return input.Length > 0 && input.All(c => IsCell(c)) ? input : FromDots(input);
    }

    /// <summary>
    /// Perkins-style six-key entry: F=1 D=2 S=3 J=4 K=5 L=6 (A=7, ;=8 for eight-dot).
    /// Returns the cell for a chord such as "FDJ" (dots 1-2-4).
    /// </summary>
    public static char FromChord(IEnumerable<char> keys)
    {
        int bits = 0;
        foreach (var k in keys)
        {
            bits |= char.ToUpperInvariant(k) switch
            {
                'F' => 1, 'D' => 2, 'S' => 4, 'J' => 8, 'K' => 16, 'L' => 32, 'A' => 64, ';' => 128,
                _ => throw new ArgumentException($"Key '{k}' is not a braille key (F D S J K L, A ;)"),
            };
        }
        return (char)(0x2800 + bits);
    }

    /// <summary>Spoken form for screen readers: "จุด 1 2 4 5" / "ช่องว่าง".</summary>
    public static string Speak(char cell, bool thai = true)
    {
        var dots = ToDots(cell.ToString());
        if (dots == "0") return thai ? "ช่องว่าง" : "blank";
        return (thai ? "จุด " : "dots ") + string.Join(' ', dots.ToCharArray());
    }
}
