#nullable disable
// Pure helpers shared by the Word add-in and the .NET tests (no Office or WinForms types here).
using System;
using System.Collections.Generic;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    public static class WordText
    {
        /// <summary>
        /// Converts Range.Text into plain text for the translator, one character for one character, so an
        /// offset in the result is the same offset in the Word range (Range.Start + offset).
        /// Word uses \r for paragraphs, \v (11) for manual line breaks, \f (12) for page/section breaks,
        /// \a (7) for table cell ends, 19/20/21 for field delimiters and 30/31 for hyphen controls.
        /// </summary>
        public static string Normalize(string rangeText)
        {
            if (string.IsNullOrEmpty(rangeText)) return string.Empty;
            var sb = new StringBuilder(rangeText.Length);
            foreach (var ch in rangeText)
            {
                switch (ch)
                {
                    case '\r': case '\v': case '\f': sb.Append('\n'); break;
                    case '\a': sb.Append('\n'); break;              // end of a table cell / row
                    case '\t': sb.Append(' '); break;
                    case (char)30: sb.Append('-'); break;           // non-breaking hyphen
                    case (char)31: sb.Append('​'); break;      // optional hyphen: a break hint, no cell
                    case (char)19: case (char)20: case (char)21:
                    case (char)1: case (char)2: case (char)5: case (char)8:
                        sb.Append(' '); break;                      // field marks, pictures, notes, anchors
                    case ' ': sb.Append(' '); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>The source text a braille line came from, for interline (ink above/below braille) print.</summary>
        public static string LineSource(string source, IEnumerable<(int Start, int Length)> spans)
        {
            int lo = int.MaxValue, hi = -1;
            foreach (var s in spans)
            {
                if (s.Start < 0 || s.Length <= 0) continue;
                lo = Math.Min(lo, s.Start); hi = Math.Max(hi, s.Start + s.Length);
            }
            if (hi < 0 || source == null || lo >= source.Length) return string.Empty;
            hi = Math.Min(hi, source.Length);
            var t = source.Substring(lo, hi - lo).Replace('\n', ' ').Replace("​", "");
            return t.Trim();
        }

        /// <summary>A correction must be one word: no spaces, not empty.</summary>
        public static string ValidateWord(string word)
        {
            var w = (word ?? "").Trim().Replace("​", "");
            if (w.Length == 0) throw new ArgumentException("ยังไม่ได้ระบุคำ");
            foreach (var ch in w) if (char.IsWhiteSpace(ch)) throw new ArgumentException("คำที่จะแก้ต้องเป็นคำเดียว ไม่มีช่องว่าง");
            return w;
        }

        /// <summary>Accepts "1245 136", "1245-136", "1245,136"; 0 is a blank cell. Returns "1245-136".</summary>
        public static string NormalizeDots(string dots)
        {
            var parts = (dots ?? "").Split(new[] { ' ', '-', ',', '/', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) throw new ArgumentException("ยังไม่ได้พิมพ์จุดอักษรเบรลล์");
            foreach (var p in parts)
            {
                var seen = new HashSet<char>();
                foreach (var ch in p)
                {
                    if (ch < '0' || ch > '8') throw new ArgumentException("จุดต้องเป็นตัวเลข 1–8 (0 = ช่องว่าง): " + p);
                    if (!seen.Add(ch)) throw new ArgumentException("จุดซ้ำในช่องเดียวกัน: " + p);
                }
                if (p.Length > 1 && p.Contains("0")) throw new ArgumentException("0 ใช้ได้เฉพาะช่องว่างทั้งช่อง: " + p);
            }
            return string.Join("-", parts);
        }

        /// <summary>Dots string → Unicode braille, e.g. "1245-136" → "⠛⠥".</summary>
        public static string DotsToCells(string dots)
        {
            var sb = new StringBuilder();
            foreach (var p in NormalizeDots(dots).Split('-'))
            {
                int bits = 0;
                foreach (var ch in p) if (ch != '0') bits |= 1 << (ch - '1');
                sb.Append((char)(0x2800 + bits));
            }
            return sb.ToString();
        }

        /// <summary>Unicode braille cell → "1 2 4 5" (or "ว่าง").</summary>
        public static string CellDots(char cell)
        {
            int bits = cell - 0x2800;
            if (bits < 0 || bits > 255) return "";
            if (bits == 0) return "ว่าง";
            var parts = new List<string>();
            for (int i = 0; i < 8; i++) if ((bits & (1 << i)) != 0) parts.Add((i + 1).ToString());
            return string.Join(" ", parts);
        }

        /// <summary>Six-key entry: F D S J K L = dots 1–6, A = 7, ; = 8 (works with Thai or English layout).</summary>
        public static int ChordDot(int virtualKey)
        {
            switch (virtualKey)
            {
                case 0x46: return 1; // F
                case 0x44: return 2; // D
                case 0x53: return 3; // S
                case 0x4A: return 4; // J
                case 0x4B: return 5; // K
                case 0x4C: return 6; // L
                case 0x41: return 7; // A
                case 0xBA: return 8; // ; (OEM_1)
                default: return 0;
            }
        }

        public static string FlagText(string flag)
        {
            switch (flag)
            {
                case "SegmentationDisputed": return "ตัวตัดคำเห็นไม่ตรงกัน";
                case "UnknownWord": return "ไม่มีในพจนานุกรม";
                case "LowOcrConfidence": return "OCR ไม่มั่นใจ";
                case "FormatJoined": return "รวมบรรทัดเป็นย่อหน้าเดียว (F4 แก้)";
                case "FormatHeading": return "โปรแกรมเดาว่าเป็นหัวเรื่อง (F4 แก้)";
                case "FormatList": return "โปรแกรมเดาว่าเป็นรายการข้อ (F4 แก้)";
                case "CheckHardSplit": case "CheckUndefined": case "CheckPrintPage": case "CheckGraphic":
                case "CheckVolume": case "CheckContents": case "CheckWidth": return "ตรวจก่อนพิมพ์";
                default: return flag;
            }
        }

        public static string ReviewLabel(string text, IEnumerable<string> flags)
        {
            var parts = new List<string>();
            if (flags != null) foreach (var f in flags) parts.Add(FlagText(f));
            return parts.Count == 0 ? text : text + " — " + string.Join(", ", parts);
        }
    }
}
