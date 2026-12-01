using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.WordAddin.Logic;

/// <summary>"As you see" (ตามที่เห็น): pages are the text area, margins are added when embossing.</summary>
static class AsSeenTests
{
    public static void Run(T t, ThaiSegmenter seg)
    {
        var text = "# บทที่หนึ่ง\n" + string.Concat(Enumerable.Repeat("แมวกินปลาทูทุกวันที่บ้านของคุณยายในต่างจังหวัดและนอนหลับใต้ต้นมะม่วง\n", 30));
        BrailleProfile P(bool asSeen, BookOptions? book = null) => new()
        {
            Table = "th-g1.utb", CellsPerLine = 32, LinesPerPage = 28, MarginTop = 1, MarginBottom = 0, MarginLeft = 2, MarginRight = 0,
            PageNumbers = PageNumberPosition.TopLeft, MarkdownHeadings = true, MarginsAtPrint = asSeen, Book = book ?? new BookOptions(),
        };

        t.Test("as you see: line 1 cell 1, full pages, the same breaks as with the margins inside", () =>
        {
            var seen = new BrailleEngine(P(true), seg).Translate(text).Document;
            var classic = new BrailleEngine(P(false), seg).Translate(text).Document;
            T.Eq(30, seen.CellsPerLine); T.Eq(27, seen.LinesPerPage);
            T.Eq(classic.Pages.Count, seen.Pages.Count);
            T.True(seen.Pages.All(p => p.Lines.Count == 27), "every page 27 lines");
            T.True(seen.Pages[0].Lines[0].ToString().StartsWith("⠼"), "page number on line 1 cell 1");
            for (int p = 0; p < seen.Pages.Count; p++)
            {
                var a = seen.Pages[p].Lines.Select(l => l.ToString()).Where(l => l.Length > 0).ToList();
                var b = classic.Pages[p].Lines.Select(l => l.ToString()).Where(l => l.Length > 0).Select(l => l[2..]).ToList();
                T.Eq(string.Join("|", b), string.Join("|", a), "page " + (p + 1));
            }
        });

        t.Test("as you see: embossing adds the page margins and gives exactly the BRF with the margins inside", () =>
        {
            var seen = BrailleWriters.ToBrf(new BrailleEngine(P(true), seg).Translate(text).Document);
            var classic = BrailleWriters.ToBrf(new BrailleEngine(P(false), seg).Translate(text).Document);
            T.True(!seen.StartsWith("\r\n") && seen.StartsWith("#A"), "the file starts at the top left");
            var trim = new Func<string, string>(b => string.Join("\f", BrfPages.Split(b).Select(pg => pg.TrimEnd('\r', '\n'))));
            T.Eq(trim(classic), trim(BrfPages.AddMargins(seen, 1, 2)));
        });

        t.Test("a book keeps its volumes and page labels (ก2) with the margins inside too", () =>
        {
            var book = new BookOptions { Cover = true, Contents = true, VolumePages = 4, Title = "แมว" };
            var many = string.Concat(Enumerable.Range(1, 4).Select(c => $"# บทที่ {c}\n" + string.Concat(Enumerable.Repeat("แมวกินปลาทูทุกวันที่บ้านของคุณยายในต่างจังหวัด\n", 25))));
            foreach (var asSeen in new[] { false, true })
            {
                var d = new BrailleEngine(P(asSeen, book), seg).Translate(many).Document;
                T.True(d.Volumes.Count > 1, "volumes " + asSeen);
                T.True(d.Pages.Any(p => p.Prelim && p.Label == "ก2"), "labels " + asSeen);
            }
        });
    }
}
