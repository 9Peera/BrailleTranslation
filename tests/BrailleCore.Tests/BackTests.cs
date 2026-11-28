using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

/// <summary>Back-translation (braille → Thai) measured by round trips through every Thai table.</summary>
static class BackTests
{
    static int Lev(string a, string b)
    {
        var d = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) d[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int p = d[0]; d[0] = i;
            for (int j = 1; j <= b.Length; j++) { int t = d[j]; d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), p + (a[i - 1] == b[j - 1] ? 0 : 1)); p = t; }
        }
        return d[b.Length];
    }

    public static void Run(T t, ThaiSegmenter seg)
    {
        var sentences = File.ReadLines(DataPaths.Corpus("thai-sentences.txt")).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        sentences.Add("เมื่อ พ.ศ. 2482 นักเรียน 35 คน ได้รับ ABC ทุน ราคา 1,250 บาท ๒๕๖๙ (ข่าว)");
        foreach (var table in new[] { "th-g0.utb", "th-g1.utb", "th-g2.ctb" })
            t.Test($"back-translation round trip, {table}", () =>
            {
                var bt = BackTranslator.For(table, seg);
                var tl = BrailleEngine.ResolveTable(table);
                int exact = 0; long dist = 0, total = 0; string? firstBad = null;
                foreach (var s in sentences)
                {
                    var back = bt.Decode(Louis.Translate(tl, s).Cells);
                    if (back == s) exact++; else firstBad ??= s + " → " + back;
                    dist += Lev(s, back); total += s.Length;
                }
                double acc = 100.0 * (1 - (double)dist / total);
                Console.WriteLine($"      {table}: {exact}/{sentences.Count} sentences exact, character accuracy {acc:F2}%");
                T.True(acc >= 99.5, $"accuracy {acc:F2}% — {firstBad}");
            });

        t.Test("back-translate BRF and PEF files: headings, paragraphs, page numbers dropped", () =>
        {
            var engine = new BrailleEngine(new BrailleProfile { Table = "th-g1.utb", CellsPerLine = 24, LinesPerPage = 4, MarkdownHeadings = true, PageNumbers = PageNumberPosition.BottomRight }, seg);
            var src = "# อักษรเบรลล์ไทย\nนักเรียนตาบอดอ่านหนังสือเบรลล์ที่ศูนย์การศึกษาพิเศษจังหวัดขอนแก่น\nครูสอนนักเรียนให้อ่านออกเขียนได้";
            var r = engine.Translate(src);
            var dir = Path.Combine(Path.GetTempPath(), "tbs-back-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);
            var brf = Path.Combine(dir, "a.brf"); File.WriteAllText(brf, BrailleWriters.ToBrf(r.Document));
            var pef = Path.Combine(dir, "a.pef"); File.WriteAllText(pef, BrailleWriters.ToPef(r.Document, "a"));
            var txt = Path.Combine(dir, "a.txt"); File.WriteAllText(txt, BrailleWriters.ToUnicodeText(r.Document, false));
            T.True(r.Document.Pages.Count >= 2, "several pages");
            var bt = BackTranslator.For("th-g1.utb", seg);
            foreach (var f in new[] { brf, pef, txt })
                T.Eq(src, BrailleReader.BackTranslateFile(f, bt), Path.GetFileName(f));
        });
    }
}
