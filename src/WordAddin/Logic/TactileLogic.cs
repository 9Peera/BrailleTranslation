#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Tactile graphics helpers without Windows UI (testable): BRF of a cell graphic, document markers, options.</summary>
    public static class TactileLogic
    {
        public static readonly string[] Modes = { "Auto", "Lines", "Areas" };
        public static readonly string[] ModeNames =
        {
            "อัตโนมัติ: เส้นคงเป็นเส้น พื้นที่ใหญ่เป็นเส้นขอบ (แผนภาพ แผนที่)",
            "ลายเส้น: เปลี่ยนทุกอย่างเป็นเส้นขอบ (ภาพถ่าย ภาพระบายสี)",
            "พื้นที่ทึบ: ส่วนที่มืดเต็มไปด้วยจุด (เงา แผนภูมิแท่ง)",
        };
        public static readonly string[] Kinds = { "cells", "high" };
        public static readonly string[] KindNames =
        {
            "ภาพอักษรเบรลล์: ใช้ได้กับทุกเครื่อง บันทึก BRF ได้ แทรกในเอกสารได้",
            "ภาพความละเอียดสูง: พิมพ์ผ่านไดรเวอร์ Windows ของเครื่อง (เช่น Index)",
        };

        /// <summary>North American ASCII braille, the same table as the translator's BRF writer.</summary>
        public const string BrfTable = " A1B'K2L@CIF/MSP\"E3H9O6R^DJG>NTQ,*5<-U8V.%[$+X!&;:4\\0Z7(_?W]#Y)=";

        /// <summary>Braille-cell lines → BRF pages of <paramref name="lines"/> lines (dots 7 and 8 are dropped).</summary>
        public static string Brf(IList<string> rows, int lines)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0 && lines > 0 && i % lines == 0) sb.Append('\f');
                foreach (var c in rows[i])
                {
                    int b = c >= '⠀' && c <= '⣿' ? (c - 0x2800) & 0x3F : 0;
                    sb.Append(BrfTable[b]);
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>Pages a cell graphic fills at <paramref name="lines"/> lines per page.</summary>
        public static int Pages(int rows, int lines) => lines <= 0 ? 1 : Math.Max(1, (rows + lines - 1) / lines);

        /// <summary>The marker the tool inserts: [[ภาพนูน "path" options description]].</summary>
        public static string Marker(string path, string options, string description)
        {
            var sb = new StringBuilder("[[ภาพนูน ");
            sb.Append(path.IndexOf(' ') >= 0 ? "\"" + path + "\"" : path);
            if (!string.IsNullOrWhiteSpace(options)) sb.Append(' ').Append(options.Trim());
            if (!string.IsNullOrWhiteSpace(description)) sb.Append(' ').Append(description.Replace("]]", "] ]").Replace("\n", " ").Trim());
            return sb.Append("]]").ToString();
        }

        /// <summary>Marker options in the translator's words (TactileGraphic.FormatOptions).</summary>
        public static string Options(string mode, int? threshold, int thicken, bool invert)
        {
            var w = new List<string>();
            if (mode == "Lines") w.Add("แบบ=เส้น");
            else if (mode == "Areas") w.Add("แบบ=พื้นที่");
            if (threshold.HasValue) w.Add("เข้ม=" + threshold.Value);
            if (thicken > 0) w.Add("หนา=" + thicken);
            if (invert) w.Add("กลับสี");
            return string.Join(" ", w);
        }

        /// <summary>The words of a [[ภาพนูน …]] marker as fields (the same words as TactileGraphic.ParseOptions).</summary>
        public sealed class MarkerOptions
        {
            public string Mode = "Auto";
            public int? Threshold, Cells, Lines;
            public int Thicken, Speck = 2;
            public bool Invert, Center, NewPage;

            public static MarkerOptions Parse(string words)
            {
                var o = new MarkerOptions();
                foreach (var w in (words ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = w.Split(new[] { '=' }, 2);
                    string k = kv[0].ToLowerInvariant(), v = kv.Length > 1 ? kv[1] : "";
                    int n;
                    bool num = int.TryParse(v, out n);
                    if (k == "แบบ" || k == "mode") o.Mode = v == "เส้น" || v == "lines" ? "Lines" : v == "พื้นที่" || v == "areas" ? "Areas" : "Auto";
                    else if ((k == "เข้ม" || k == "threshold") && num) o.Threshold = Math.Max(1, Math.Min(254, n));
                    else if ((k == "หนา" || k == "thicken") && num) o.Thicken = Math.Max(0, Math.Min(5, n));
                    else if ((k == "ลบจุด" || k == "speck") && num) o.Speck = Math.Max(0, Math.Min(50, n));
                    else if ((k == "กว้าง" || k == "cells") && num) o.Cells = Math.Max(2, Math.Min(200, n));
                    else if ((k == "สูง" || k == "lines") && num) o.Lines = Math.Max(1, Math.Min(200, n));
                    else if (k == "กลับสี" || k == "invert") o.Invert = true;
                    else if (k == "กลาง" || k == "center") o.Center = true;
                    else if (k == "หน้าใหม่" || k == "newpage") o.NewPage = true;
                }
                return o;
            }

            public string Format()
            {
                var w = new List<string>();
                var mode = Options(Mode, Threshold, Thicken, Invert);
                if (mode.Length > 0) w.Add(mode);
                if (Speck != 2) w.Add("ลบจุด=" + Speck);
                if (Cells.HasValue) w.Add("กว้าง=" + Cells.Value);
                if (Lines.HasValue) w.Add("สูง=" + Lines.Value);
                if (Center) w.Add("กลาง");
                if (NewPage) w.Add("หน้าใหม่");
                return string.Join(" ", w);
            }
        }

        /// <summary>Folder for pictures converted for documents (JPEG/GIF/TIFF → PNG the translator reads).</summary>
        public static string GraphicsFolder()
        {
            var home = Environment.GetEnvironmentVariable("TBS_HOME");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThaiBrailleStudio");
            var d = Path.Combine(home, "graphics");
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>True when the translator reads the file itself (PNG, BMP, PGM/PBM).</summary>
        public static bool ReadableByTranslator(string path)
        {
            var e = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return e == ".png" || e == ".bmp" || e == ".pgm" || e == ".pbm";
        }
    }
}
