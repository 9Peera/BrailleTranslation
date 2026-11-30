using ThaiBraille.Core;
using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

/// <summary>Thai × English grade combinations and the other languages.</summary>
static class LanguageTests
{
    public static void Run(T t, ThaiSegmenter seg)
    {
        string Cells(string table, string text, Dictionary<string, string>? langs = null) =>
            string.Concat(new BrailleEngine(new BrailleProfile { Table = table, CellsPerLine = 10_000, ParagraphIndent = 0,
                LanguageTables = langs ?? new() }, seg).Translate(text).Tokens.Select(k => k.Cells));

        t.Test("catalogue: 15 Thai × English tables, each loads; defaults keep their old names", () =>
        {
            T.Eq(15, TableCatalog.All.Count(x => x.ThaiGrade != null));
            T.Eq("th-g1.utb", TableCatalog.ThaiWith("g1", null));
            T.Eq("th-g2.ctb", TableCatalog.ThaiWith("g2", "ueb-g2"));
            T.Eq("th-g1-ueb-g2.ctb", TableCatalog.ThaiWith("g1", "ueb-g2"));
            T.Eq(("g0", "ebae-g1"), TableCatalog.SplitThai("th-g0-ebae-g1.ctb")!.Value);
            foreach (var x in TableCatalog.All.Where(x => x.ThaiGrade != null))
                T.True(Louis.Translate(BrailleEngine.ResolveTable(x.File), "แมว cat").Cells.Length > 0, x.File);
            T.Throws(() => TableCatalog.ThaiWith("g3", null));
        });

        t.Test("English grade follows the choice, Thai stays the same", () =>
        {
            var thai1 = Cells("th-g1.utb", "แมว");
            T.Eq(thai1, Cells("th-g1-ueb-g2.ctb", "แมว"));
            T.Eq(thai1, Cells("th-g1-ebae-g2.ctb", "แมว"));
            T.True(Cells("th-g1-ueb-g2.ctb", "the").Contains('⠮'), "UEB grade 2: the = ⠮");
            T.True(!Cells("th-g1.utb", "the").Contains('⠮'), "UEB grade 1 spells the");
            T.True(Cells("th-g0-ebae-g2.ctb", "and").Contains('⠯'), "EBAE grade 2: and = ⠯");
            T.True(Cells("th-g2-ueb-g1.ctb", "the") != Cells("th-g2.ctb", "the"), "Thai g2 with English g1");
        });

        t.Test("other languages: every catalogue table loads", () =>
        {
            foreach (var x in TableCatalog.All.Where(x => x.ThaiGrade == null))
                T.True(Louis.Translate(BrailleEngine.ResolveTable(TableCatalog.Loadable(x.File)), "a").Cells.Length > 0, x.File);
        });

        t.Test("scripts: Lao, Khmer, Burmese, Korean, Chinese, Japanese, Latin", () =>
        {
            T.Eq("lao", Scripts.Of("ສະບາຍດີ")); T.Eq("khmer", Scripts.Of("ជំរាបសួរ")); T.Eq("myanmar", Scripts.Of("မင်္ဂလာပါ"));
            T.Eq("hangul", Scripts.Of("안녕")); T.Eq("han", Scripts.Of("你好")); T.Eq("kana", Scripts.Of("こんにちは"));
            T.Eq("latin", Scripts.Of("Việt")); T.Eq("thai", Scripts.Of("ไทย")); T.Eq<string?>(null, Scripts.Of(" 12, "));
        });

        t.Test("a Lao or Korean phrase in Thai text uses its own table", () =>
        {
            var lao = Louis.Translate(BrailleEngine.ResolveTable("lo-g1.utb"), "ສະບາຍດີ").Cells;
            T.True(Cells("th-g1.utb", "ภาษาลาว ສະບາຍດີ").EndsWith(lao), "Lao run → lo-g1");
            var ko = Louis.Translate(BrailleEngine.ResolveTable("ko-g2.ctb"), "안녕").Cells;
            T.True(Cells("th-g1.utb", "เกาหลี 안녕", new() { ["hangul"] = "ko-g2.ctb" }).EndsWith(ko), "chosen Korean table");
            var zh = Louis.Translate(BrailleEngine.ResolveTable("zh-chn.ctb"), "你好").Cells;
            T.True(Cells("th-g1.utb", "จีน 你好").EndsWith(zh), "Chinese run → zh-chn");
        });

        t.Test("main language other than Thai: Thai words still use the Thai table", () =>
        {
            var thai = Cells("th-g1.utb", "แมว");
            T.True(Cells("lo-g1.utb", "ສະບາຍດີ แมว").EndsWith(thai), "Thai inside Lao");
            T.Eq(Louis.Translate(BrailleEngine.ResolveTable("id-g1.utb"), "Selamat pagi").Cells, Cells("id-g1.utb", "Selamat pagi"));
        });

        t.Test("Indonesian: capital, number sign, letters", () =>
        {
            var c = Cells("id-g1.utb", "Indonesia 2026");
            T.Eq("⠠⠊⠝⠙⠕⠝⠑⠎⠊⠁⠀⠼⠃⠚⠃⠋", c);
        });

        t.Test("corrections for Thai words follow the Thai grade across English choices", () =>
        {
            var r = new CorrectionRule { Kind = RuleKind.Braille, Source = "แมว", Result = "⠁", Table = "th-g1.utb" };
            T.True(r.AppliesTo("th-g1-ebae-g2.ctb"), "same Thai grade");
            T.True(!r.AppliesTo("th-g2.ctb"), "other Thai grade");
            T.True(!new CorrectionRule { Kind = RuleKind.Braille, Source = "cat", Result = "⠁", Table = "th-g1.utb" }.AppliesTo("th-g1-ueb-g2.ctb"), "English word: exact table");
        });

        t.Test("Word/Studio/NVDA choices list exactly the catalogue's tables", () =>
        {
            var root = AppContext.BaseDirectory;
            while (root != null && !Directory.Exists(Path.Combine(root, "src", "WordAddin"))) root = Path.GetDirectoryName(root);
            if (root == null) return;
            var catalogue = TableCatalog.All.Where(x => x.ThaiGrade == null).Select(x => x.File).ToHashSet();
            foreach (var f in new[] { "src/WordAddin/Logic/Translations.cs", "nvda-addon/addon/globalPlugins/thaiBrailleStudio/logic.py" })
            {
                var path = Path.Combine(root, f);
                if (!File.Exists(path)) continue;
                var listed = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), @"""([a-z0-9-]+\.(?:utb|ctb))""")
                    .Select(m => m.Groups[1].Value).Where(x => !x.StartsWith("th-")).ToHashSet();
                T.True(listed.SetEquals(catalogue), f + ": " + string.Join(",", listed.Except(catalogue).Concat(catalogue.Except(listed))));
            }
        });

        t.Test("[[การแปล …]] choices", () =>
        {
            T.Eq<string?>("th-g2.ctb", TableCatalog.ParseChoice("ไทยเกรด 2", "th-g1.utb"));
            T.Eq<string?>("th-g1-ueb-g2.ctb", TableCatalog.ParseChoice("อังกฤษ UEB 2", "th-g1.utb"));
            T.Eq<string?>("th-g2-ebae-g1.ctb", TableCatalog.ParseChoice("ไทย 2 อังกฤษ EBAE 1", "th-g1.utb"));
            T.Eq<string?>("th-g0-comp.ctb", TableCatalog.ParseChoice("g0 comp", "th-g1.utb"));
            T.Eq<string?>("th-g2-comp.ctb", TableCatalog.ParseChoice("คอมพิวเตอร์", "th-g2.ctb"));
            T.Eq<string?>("lo-g1.utb", TableCatalog.ParseChoice("ลาว", "th-g1.utb"));
            T.Eq<string?>("ko-g2.ctb", TableCatalog.ParseChoice("เกาหลี ย่อ", "th-g1.utb"));
            T.Eq<string?>("vi-vn-g2.ctb", TableCatalog.ParseChoice("vi-vn-g2.ctb", "th-g1.utb"));
            T.Eq<string?>(null, TableCatalog.ParseChoice("เดิม", "th-g2.ctb"));
            T.Throws(() => TableCatalog.ParseChoice("คลิงออน", "th-g1.utb"));
        });

        t.Test("[[การแปล …]] switches the translation from that point", () =>
        {
            var g1 = Cells("th-g1.utb", "the cat");
            var g2 = Cells("th-g1-ueb-g2.ctb", "the cat");
            var all = Cells("th-g1.utb", "the cat\n[[การแปล อังกฤษ UEB 2]]\nthe cat\n[[การแปล เดิม]]\nthe cat");
            T.Eq(g1 + g2 + g1, all);
            var mid = Cells("th-g1.utb", "the cat [[การแปล UEB 2]]the cat");
            T.True(mid.StartsWith(g1) && mid.EndsWith(g2), mid);
            T.Throws(() => Cells("th-g1.utb", "[[การแปล ไม่มี]]แมว"));
        });

        t.Test("back-translation of another language", () =>
        {
            var bt = BackTranslator.For("id-g1.utb", seg);
            T.Eq("Selamat pagi", bt.Decode(Cells("id-g1.utb", "Selamat pagi")));
        });
    }
}
