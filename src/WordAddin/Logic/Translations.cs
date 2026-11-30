#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>A language the document can be written in, with its braille grades (table files).</summary>
    public sealed class TranslationLanguage
    {
        public string Id, Name, Script;
        public string[] Tables, GradeNames;
        public override string ToString() => Name;
    }

    /// <summary>
    /// The translation choices shown in settings: the main language; for Thai the Thai grade and the English code
    /// used for English words; for another language its grade. Mirrors TableCatalog in BrailleCore (checked by a test).
    /// </summary>
    public static class Translations
    {
        public static readonly string[] ThaiGrades = { "g1", "g2", "g0" };
        public static readonly string[] ThaiGradeNames = { "ไทยเกรด 1 (ค่าเริ่มต้น)", "ไทยเกรด 2 (อักษรย่อ)", "ไทยเกรด 0 (แปลตามอักษรตัวพิมพ์)" };
        public static readonly string[] English = { "ueb-g1", "ueb-g2", "ebae-g1", "ebae-g2", "comp" };
        public static readonly string[] EnglishNames =
        {
            "อังกฤษ UEB เกรด 1 (ไม่ย่อ)", "อังกฤษ UEB เกรด 2 (ย่อ)",
            "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 1", "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 2",
            "อักษรเบรลล์คอมพิวเตอร์ (รหัส อีเมล เว็บไซต์)",
        };
        private static readonly Dictionary<string, string> DefaultEnglish = new Dictionary<string, string> { { "g0", "ueb-g1" }, { "g1", "ueb-g1" }, { "g2", "ueb-g2" } };
        private static readonly Dictionary<string, string> ThaiFile = new Dictionary<string, string> { { "g0", "th-g0.utb" }, { "g1", "th-g1.utb" }, { "g2", "th-g2.ctb" } };

        public static readonly TranslationLanguage[] Languages =
        {
            L("th", "ไทย (ค่าเริ่มต้น)", "thai"),
            L("lo", "ลาว", "lao", "lo-g1.utb", "ไม่ย่อ"),
            L("km", "กัมพูชา (เขมร)", "khmer", "km-g1.utb", "ไม่ย่อ"),
            L("my", "พม่า", "myanmar", "my-g1.utb", "ไม่ย่อ", "my-g2.ctb", "ย่อ"),
            L("vi", "เวียดนาม", "latin", "vi-vn-g0.utb", "ไม่ย่อ", "vi-vn-g1.ctb", "ย่อบางส่วน", "vi-vn-g2.ctb", "ย่อเต็ม"),
            L("ms", "มลายู", "latin", "ms-my-g2.ctb", "ย่อ"),
            L("id", "อินโดนีเซีย", "latin", "id-g1.utb", "ไม่ย่อ"),
            L("fil", "ฟิลิปปินส์ (ตากาล็อก)", "latin", "fil-g2.ctb", "ย่อ"),
            L("en", "อังกฤษ", "latin", "en-ueb-g1.ctb", "UEB เกรด 1", "en-ueb-g2.ctb", "UEB เกรด 2", "en-us-g1.ctb", "EBAE เกรด 1", "en-us-g2.ctb", "EBAE เกรด 2"),
            L("zh", "จีนกลาง (แผ่นดินใหญ่)", "han", "zh-chn.ctb", "อักษรเบรลล์จีนปัจจุบัน"),
            L("zh-tw", "จีนกลาง (ไต้หวัน)", "han", "zh-tw.ctb", "จู้อิน"),
            L("yue", "กวางตุ้ง (ฮ่องกง)", "han", "zh-hk.ctb", "ฮ่องกง"),
            L("ja", "ญี่ปุ่น", "kana", "ja-rokutenkanji.utb", "6 จุด", "ja-kantenji.utb", "คันจิ 8 จุด (คันเท็นจิ)"),
            L("ko", "เกาหลี", "hangul", "ko-g1.ctb", "ไม่ย่อ", "ko-g2.ctb", "ย่อ", "ko-2006-g1.ctb", "ไม่ย่อ มาตรฐานปี 2006", "ko-2006-g2.ctb", "ย่อ มาตรฐานปี 2006"),
        };

        private static TranslationLanguage L(string id, string name, string script, params string[] pairs) => new TranslationLanguage
        {
            Id = id, Name = name, Script = script,
            Tables = pairs.Where((x, i) => i % 2 == 0).ToArray(),
            GradeNames = pairs.Where((x, i) => i % 2 == 1).ToArray(),
        };

        /// <summary>Thai grade (g0/g1/g2) + English key → table file; the defaults keep their original names.</summary>
        public static string ThaiTable(string grade, string english)
        {
            if (!ThaiFile.ContainsKey(grade ?? "")) grade = "g1";
            if (Array.IndexOf(English, english) < 0) english = DefaultEnglish[grade];
            return english == DefaultEnglish[grade] ? ThaiFile[grade] : "th-" + grade + "-" + english + ".ctb";
        }

        /// <summary>(grade, english) of a Thai table, or null.</summary>
        public static Tuple<string, string> SplitThai(string table)
        {
            foreach (var g in ThaiGrades)
                foreach (var e in English)
                    if (ThaiTable(g, e) == table) return Tuple.Create(g, e);
            return null;
        }

        public static bool IsKnown(string table) => SplitThai(table) != null || Languages.Any(l => l.Tables.Contains(table));

        public static TranslationLanguage LanguageOf(string table) =>
            SplitThai(table) != null ? Languages[0] : Languages.FirstOrDefault(l => l.Tables.Contains(table)) ?? Languages[0];

        /// <summary>"ไทยเกรด 1 + อังกฤษ UEB เกรด 2" or "ลาว ไม่ย่อ" — the summary shown under the choices.</summary>
        public static string Describe(string table, string thaiTable = null)
        {
            var t = SplitThai(table);
            if (t != null)
                return ThaiGradeNames[Array.IndexOf(ThaiGrades, t.Item1)].Replace(" (ค่าเริ่มต้น)", "") + " + " + EnglishNames[Array.IndexOf(English, t.Item2)];
            var l = LanguageOf(table);
            var name = l.Name + " " + l.GradeNames[Math.Max(0, Array.IndexOf(l.Tables, table))];
            var th = SplitThai(thaiTable ?? "th-g1.utb");
            return th == null ? name : name + " · คำภาษาไทยใช้" + Describe(thaiTable ?? "th-g1.utb").Split('+')[0].TrimEnd();
        }

        /// <summary>Ready-made choices for the quick switch (ribbon menu, NVDA gesture).</summary>
        public static readonly string[] Presets =
        {
            "th-g1.utb", "th-g1-ueb-g2.ctb", "th-g2.ctb", "th-g2-ueb-g1.ctb", "th-g0.utb", "th-g1-ebae-g1.ctb", "th-g1-comp.ctb",
        };

        /// <summary>The next preset after <paramref name="table"/> (wraps), for a quick switch key.</summary>
        public static string NextPreset(string table)
        {
            int i = Array.IndexOf(Presets, table);
            return Presets[(i + 1) % Presets.Length];
        }
    }
}
