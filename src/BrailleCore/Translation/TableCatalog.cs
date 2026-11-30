using ThaiBraille.Core.Native;

namespace ThaiBraille.Core.Translation;

/// <summary>A braille table the program offers: file, language, grade and the script it is used for.</summary>
public sealed record TableInfo(string File, string Language, string LanguageName, string GradeName, string Script,
    string? ThaiGrade = null, string? English = null)
{
    /// <summary>"ไทยเกรด 1 + อังกฤษ UEB เกรด 2", "ลาว (ไม่ย่อ)", "เวียดนาม (ย่อเต็ม)"</summary>
    public string DisplayName => ThaiGrade is null ? $"{LanguageName} ({GradeName})" : GradeName;
}

/// <summary>
/// Every table offered: Thai (grade 0, 1, 2) combined with each English code (UEB 1/2, EBAE 1/2, computer braille),
/// and the other languages. Script names are those of <see cref="Scripts.Of"/>.
/// </summary>
public static class TableCatalog
{
    /// <summary>English codes inside Thai text: key, Thai name, liblouis table.</summary>
    public static readonly (string Key, string Name, string File)[] English =
    {
        ("ueb-g1", "อังกฤษ UEB เกรด 1 (ไม่ย่อ)", "en-ueb-g1.ctb"),
        ("ueb-g2", "อังกฤษ UEB เกรด 2 (ย่อ)", "en-ueb-g2.ctb"),
        ("ebae-g1", "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 1", "en-us-g1.ctb"),
        ("ebae-g2", "อังกฤษแบบอเมริกันเดิม (EBAE) เกรด 2", "en-us-g2.ctb"),
        ("comp", "อักษรเบรลล์คอมพิวเตอร์ (รหัส อีเมล เว็บไซต์)", "en-us-comp6.ctb"),
    };

    public static readonly (string Key, string Name, string File, string DefaultEnglish)[] ThaiGrades =
    {
        ("g0", "ไทยเกรด 0 (แปลตามอักษรตัวพิมพ์)", "th-g0.utb", "ueb-g1"),
        ("g1", "ไทยเกรด 1", "th-g1.utb", "ueb-g1"),
        ("g2", "ไทยเกรด 2 (อักษรย่อ)", "th-g2.ctb", "ueb-g2"),
    };

    /// <summary>The table file for Thai grade <paramref name="grade"/> (g0/g1/g2) with English code <paramref name="english"/>.</summary>
    public static string ThaiWith(string grade, string? english)
    {
        var g = ThaiGrades.FirstOrDefault(x => x.Key == grade);
        if (g.Key is null) throw new ArgumentException($"Thai grade '{grade}': use g0, g1 or g2");
        english ??= g.DefaultEnglish;
        if (English.All(e => e.Key != english)) throw new ArgumentException($"English '{english}': use " + string.Join(", ", English.Select(e => e.Key)));
        return english == g.DefaultEnglish ? g.File : $"th-{grade}-{english}.ctb";
    }

    /// <summary>(Thai grade, English key) of a Thai table file, or null for another language.</summary>
    public static (string Grade, string English)? SplitThai(string file)
    {
        foreach (var g in ThaiGrades)
        {
            if (file == g.File) return (g.Key, g.DefaultEnglish);
            foreach (var e in English)
                if (file == $"th-{g.Key}-{e.Key}.ctb") return (g.Key, e.Key);
        }
        return null;
    }

    private static readonly TableInfo[] Others =
    {
        new("lo-g1.utb", "lo", "ลาว", "ไม่ย่อ", "lao"),
        new("km-g1.utb", "km", "กัมพูชา (เขมร)", "ไม่ย่อ", "khmer"),
        new("my-g1.utb", "my", "พม่า", "ไม่ย่อ", "myanmar"),
        new("my-g2.ctb", "my", "พม่า", "ย่อ", "myanmar"),
        new("vi-vn-g0.utb", "vi", "เวียดนาม", "ไม่ย่อ", "latin"),
        new("vi-vn-g1.ctb", "vi", "เวียดนาม", "ย่อบางส่วน", "latin"),
        new("vi-vn-g2.ctb", "vi", "เวียดนาม", "ย่อเต็ม", "latin"),
        new("ms-my-g2.ctb", "ms", "มลายู", "ย่อ", "latin"),
        new("id-g1.utb", "id", "อินโดนีเซีย", "ไม่ย่อ", "latin"),
        new("fil-g2.ctb", "fil", "ฟิลิปปินส์ (ตากาล็อก)", "ย่อ", "latin"),
        new("en-ueb-g1.ctb", "en", "อังกฤษ UEB", "เกรด 1", "latin"),
        new("en-ueb-g2.ctb", "en", "อังกฤษ UEB", "เกรด 2", "latin"),
        new("en-us-g1.ctb", "en", "อังกฤษแบบอเมริกันเดิม (EBAE)", "เกรด 1", "latin"),
        new("en-us-g2.ctb", "en", "อังกฤษแบบอเมริกันเดิม (EBAE)", "เกรด 2", "latin"),
        new("zh-chn.ctb", "zh", "จีนกลาง (แผ่นดินใหญ่)", "อักษรเบรลล์จีนปัจจุบัน", "han"),
        new("zh-tw.ctb", "zh-tw", "จีนกลาง (ไต้หวัน)", "จู้อิน", "han"),
        new("zh-hk.ctb", "yue", "กวางตุ้ง", "ฮ่องกง", "han"),
        new("ja-rokutenkanji.utb", "ja", "ญี่ปุ่น", "6 จุด", "kana"),
        new("ja-kantenji.utb", "ja", "ญี่ปุ่น", "คันจิ 8 จุด (คันเท็นจิ)", "kana"),
        new("ko-g1.ctb", "ko", "เกาหลี", "ไม่ย่อ", "hangul"),
        new("ko-g2.ctb", "ko", "เกาหลี", "ย่อ", "hangul"),
        new("ko-2006-g1.ctb", "ko", "เกาหลี", "ไม่ย่อ มาตรฐานปี 2006", "hangul"),
        new("ko-2006-g2.ctb", "ko", "เกาหลี", "ย่อ มาตรฐานปี 2006", "hangul"),
    };

    /// <summary>All tables: the 15 Thai × English combinations first, then the other languages.</summary>
    public static readonly IReadOnlyList<TableInfo> All =
        ThaiGrades.SelectMany(g => English.Select(e => new TableInfo(ThaiWith(g.Key, e.Key), "th", "ไทย",
                g.Name + " + " + e.Name, "thai", g.Key, e.Key)))
            .Concat(Others).ToList();

    public static TableInfo? Find(string file) => All.FirstOrDefault(t => t.File == file);

    public static bool IsThai(string file) => SplitThai(file) is not null;

    /// <summary>Default table for text in a script when the user chose none (the first one listed).</summary>
    public static string? DefaultFor(string script) => Others.FirstOrDefault(t => t.Script == script && t.Language != "en")?.File;

    /// <summary>
    /// Reads the choice in a [[การแปล …]] marker: a table file (lo-g1.utb); a Thai grade with or without English
    /// (g2, ไทยเกรด 2, ไทย 2 อังกฤษ UEB 2, g1 ebae-g1); an English choice alone (อังกฤษ 2, UEB 2, EBAE 1,
    /// คอมพิวเตอร์), which keeps the current Thai grade; a language name (ลาว, เกาหลี ย่อ). Empty, "เดิม",
    /// "ค่าเริ่มต้น" or "default" → null (back to the document's translation). Unknown → ArgumentException.
    /// </summary>
    public static string? ParseChoice(string choice, string current)
    {
        var c = choice.Trim().ToLowerInvariant();
        if (c.Length == 0 || c is "เดิม" or "ค่าเริ่มต้น" or "default" or "ปกติ") return null;
        if (Find(c) is TableInfo exact) return exact.File;
        var cur = SplitThai(current);
        string? grade = null, english = null;
        var g = System.Text.RegularExpressions.Regex.Match(c, @"(?:^|\s)(?:g|ไทยเกรด\s*|ไทย\s*เกรด\s*|ไทย\s*|thai\s*(?:grade\s*)?)([012])(?!\d)");
        if (g.Success) grade = "g" + g.Groups[1].Value;
        if (c.Contains("comp") || c.Contains("คอมพิวเตอร์")) english = "comp";
        else
        {
            var e = System.Text.RegularExpressions.Regex.Match(c, @"(ueb|ebae|อังกฤษ|english|en)[\s-]*(?:เกรด|grade|g)?\s*([12])");
            if (e.Success)
            {
                var code = e.Groups[1].Value is "ebae" || c.Contains("ebae") || c.Contains("อเมริกัน") ? "ebae" : "ueb";
                english = code + "-g" + e.Groups[2].Value;
            }
        }
        if (grade != null || english != null)
            return ThaiWith(grade ?? cur?.Grade ?? "g1", english ?? (grade == null ? cur?.English : null)
                ?? ThaiGrades.First(x => x.Key == (grade ?? cur?.Grade ?? "g1")).DefaultEnglish);
        var lang = Others.Where(t => c.StartsWith(t.LanguageName.Split(' ')[0].ToLowerInvariant(), StringComparison.Ordinal)
            || c.StartsWith(t.Language + " ", StringComparison.Ordinal) || c == t.Language).ToList();
        if (lang.Count > 0)
            return (lang.FirstOrDefault(t => c.Contains(t.GradeName.ToLowerInvariant())) ?? lang[0]).File;
        throw new ArgumentException($"[[การแปล {choice}]]: ไม่รู้จักการแปลนี้ ใช้ เช่น ไทยเกรด 2, อังกฤษ UEB 2, ลาว, เดิม");
    }

    /// <summary>The file to load: 32-bit-only tables have a 16-bit variant for liblouis built with 16-bit characters.</summary>
    public static string Loadable(string file)
    {
        if (file.StartsWith("ja-", StringComparison.Ordinal))
        {
            int size = 4;
            try { size = Louis.WidecharSize; } catch { }
            if (size == 2)
            {
                // Only the 8-dot table has a 16-bit variant (Windows and the CI builds are 32-bit).
                return "ja-kantenji-ucs2.utb";
            }
        }
        return file;
    }
}

/// <summary>Which script a piece of text is written in (by its letters).</summary>
public static class Scripts
{
    /// <summary>thai, lao, khmer, myanmar, hangul, kana, han, latin — or null when it has no letters (spaces, digits, punctuation).</summary>
    public static string? Of(string text)
    {
        foreach (var c in text)
        {
            if (c >= '฀' && c <= '๿') return "thai";
            if (c >= '຀' && c <= '໿') return "lao";
            if (c >= 'ក' && c <= '៿' || c >= '᧠' && c <= '᧿') return "khmer";
            if (c >= 'က' && c <= '႟' || c >= 'ꩠ' && c <= 'ꩿ') return "myanmar";
            if (c >= '가' && c <= '힯' || c >= 'ᄀ' && c <= 'ᇿ' || c >= '㄰' && c <= '㆏') return "hangul";
            if (c >= '぀' && c <= 'ヿ' || c >= 'ㇰ' && c <= 'ㇿ' || c >= 'ｦ' && c <= 'ﾟ') return "kana";
            if (c >= '一' && c <= '鿿' || c >= '㐀' && c <= '䶿' || c >= '豈' && c <= '﫿') return "han";
            if (char.IsLetter(c)) return "latin";
        }
        return null;
    }
}
