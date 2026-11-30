using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

/// <summary>Reading English inside Thai braille back: word lists and context, kept source, remembered readings.</summary>
static class MixedBackTests
{
    public static void Run(T t, ThaiSegmenter seg)
    {
        var mixed = File.ReadLines(DataPaths.Corpus("thai-english-sentences.txt")).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        var thai = File.ReadLines(DataPaths.Corpus("thai-sentences.txt")).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

        foreach (var (table, min) in new[] { ("th-g1.utb", 0.98), ("th-g1-ueb-g2.ctb", 0.95), ("th-g2.ctb", 0.93), ("th-g1-ebae-g2.ctb", 0.95), ("th-g1-comp.ctb", 0.95) })
            t.Test($"English inside Thai read back ({table}): at least {min:P0} of English words", () =>
            {
                var sc = BackAccuracy.Measure(table, mixed, seg);
                Console.WriteLine("      " + sc);
                T.True(sc.EnglishRecall >= min, sc.ToString() + "\n" + string.Join("\n", sc.Misses.Select(m => m.Expected + " → " + m.Actual)));
                // Thai without English must not suffer
                var th = BackAccuracy.Measure(table, thai, seg);
                T.True(th.Exact == th.Sentences, "Thai-only sentences: " + th + "\n" + string.Join("\n", th.Misses.Select(m => m.Expected + " → " + m.Actual)));
            });

        t.Test("words that read both ways are listed with the other reading", () =>
        {
            var bt = BackTranslator.For("th-g1-ueb-g2.ctb", seg);
            var e = new BrailleEngine(new BrailleProfile { Table = "th-g1-ueb-g2.ctb", CellsPerLine = 10_000, ParagraphIndent = 0, Format = FormatMode.Original }, seg);
            var cells = string.Concat(e.Translate("คำว่า good morning").Tokens.Select(k => k.Cells));
            var r = bt.DecodeDetailed(cells);
            T.True(r.Reviews.Any(v => (v.Text == "กด" && v.Alternative == "good") || (v.Text == "good" && v.Alternative == "กด")), string.Join("|", r.Reviews));
            // remembered reading wins
            var cellsGood = r.Reviews.First(v => v.Alternative == "good" || v.Text == "good").Cells;
            var fixedText = bt.DecodeDetailed(cells, new Dictionary<string, string> { [cellsGood] = "good" }).Text;
            T.Eq("คำว่า good morning", fixedText);
        });

        t.Test("source kept with BRF (file.brf.tbs) and PEF: read back exactly, edited lines decoded", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "tbs-source-tests"); Directory.CreateDirectory(dir);
            var e = new BrailleEngine(new BrailleProfile { Table = "th-g2.ctb", CellsPerLine = 40, LinesPerPage = 25, Format = FormatMode.Original }, seg);
            const string text = "แอป Be My Eyes ช่วยคนตาบอด\nกด Enter เพื่อยืนยัน";
            var r = e.Translate(text);
            var brf = Path.Combine(dir, "a.brf");
            File.WriteAllText(brf, BrailleWriters.ToBrf(r.Document));
            File.WriteAllText(brf + SourceMap.Extension, SourceMap.Build(r, "th-g2.ctb"));
            var bt = BackTranslator.For("th-g2.ctb", seg);
            var back = BrailleReader.ReadBack(brf, bt);
            T.Eq(text, back.Text);
            T.Eq(back.Lines, back.FromSource);
            var pef = Path.Combine(dir, "a.pef");
            File.WriteAllText(pef, BrailleWriters.ToPef(r.Document, "a", source: SourceMap.Build(r, "th-g2.ctb")));
            T.Eq(text, BrailleReader.ReadBack(pef, bt).Text);
            // a line changed in braille afterwards is decoded, the rest still comes from the source
            var lines = File.ReadAllText(brf).Split("\r\n").ToList();
            int li = lines.FindIndex(l => l.Trim().Length > 0);
            lines[li] = lines[li] + " A";
            File.WriteAllText(brf, string.Join("\r\n", lines));
            var edited = BrailleReader.ReadBack(brf, bt);
            T.True(edited.FromSource == edited.Lines - 1, $"{edited.FromSource}/{edited.Lines}");
            File.Delete(brf + SourceMap.Extension);
            T.Eq(0, BrailleReader.ReadBack(brf, bt).FromSource);
        });
    }
}
