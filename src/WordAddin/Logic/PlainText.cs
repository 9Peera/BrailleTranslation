#nullable disable
using System;
using System.IO;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Reading text files for the standalone app and the Notepad++ plugin.</summary>
    public static class PlainText
    {
        /// <summary>UTF-8 (with or without BOM) or UTF-16 with BOM; otherwise Thai Windows-874 (TIS-620), as Notepad saves "ANSI" on Thai Windows.</summary>
        public static string Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return Thai874(bytes); }
        }

        /// <summary>TIS-620 / Windows-874 without needing an encoding provider: Thai is U+0E01..U+0E5B at 0xA1..0xFB.</summary>
        public static string Thai874(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length);
            foreach (var b in bytes)
            {
                if (b < 0x80) sb.Append((char)b);
                else if (b == 0x80) sb.Append('€');
                else if (b == 0x85) sb.Append('…');
                else if (b >= 0x91 && b <= 0x97) sb.Append("‘’“”•–—"[b - 0x91]);
                else if (b == 0xA0) sb.Append(' ');
                else if ((b >= 0xA1 && b <= 0xDA) || (b >= 0xDF && b <= 0xFB)) sb.Append((char)(0x0E01 + b - 0xA1));
                else sb.Append('�');
            }
            return sb.ToString();
        }

        /// <summary>Same length as the input, so offsets stay valid: CR LF → space LF, a lone CR → LF.</summary>
        public static string ToTranslatorText(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i] != '\r') continue;
                c[i] = i + 1 < c.Length && c[i + 1] == '\n' ? ' ' : '\n';
            }
            return new string(c);
        }

        /// <summary>1-based line and column of an offset.</summary>
        public static Tuple<int, int> LineColumn(string s, int offset)
        {
            int line = 1, col = 1;
            for (int i = 0; i < Math.Min(offset, s.Length); i++)
            {
                if (s[i] == '\n') { line++; col = 1; }
                else col++;
            }
            return Tuple.Create(line, col);
        }
    }
}
