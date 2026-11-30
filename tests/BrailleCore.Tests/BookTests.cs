using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Segmentation;

/// <summary>Book production: page and volume breaks, volumes at chapters, cover, contents, notes; check before printing.</summary>
static class BookTests
{
    static string Book(int chapters, int paras)
    {
        var sb = new System.Text.StringBuilder("[[หน้า 1]]\n");
        for (int c = 1; c <= chapters; c++)
        {
            sb.Append($"# บทที่ {c} เรื่องของแมว\n");
            for (int i = 0; i < paras; i++) sb.Append("แมวกินปลาทูทุกวันที่บ้านของคุณยายในต่างจังหวัดและนอนหลับอยู่ใต้ต้นมะม่วงใหญ่ทุกบ่าย\n");
            sb.Append($"[[หน้า {c + 1}]]\n");
        }
        return sb.ToString();
    }

    public static void Run(T t, ThaiSegmenter seg)
    {
        BrailleProfile P(BookOptions b) => new()
        {
            Table = "th-g1.utb", CellsPerLine = 30, LinesPerPage = 20, PageNumbers = PageNumberPosition.TopLeft,
            MarkdownHeadings = true, Book = b,
        };

        t.Test("[[หน้าใหม่]] and [[เล่มใหม่]]", () =>
        {
            var e = new BrailleEngine(P(new BookOptions()), seg);
            var d = e.Translate("แมว\n[[หน้าใหม่]]\nหมา\nปลา [[หน้าใหม่]]นก").Document;
            T.Eq(3, d.Pages.Count);
            var v = e.Translate("แมว\n[[เล่มใหม่]]\nหมา").Document;
            T.Eq(2, v.Volumes.Count);
            T.Eq(2, v.Pages.Last().Volume);
        });

        t.Test("volumes split at a chapter near the size; cover and contents per volume, prelim pages numbered apart", () =>
        {
            var e = new BrailleEngine(P(new BookOptions { Cover = true, Contents = true, VolumePages = 10, Title = "นิทานแมว", Producer = "มูลนิธิ" }), seg);
            var d = e.Translate(Book(6, 16)).Document;
            T.True(d.Volumes.Count >= 2, "volumes " + d.Volumes.Count);
            foreach (var v in d.Volumes)
            {
                var pages = d.Pages.Skip(v.FirstPage).Take(v.PageCount).ToList();
                T.True(pages[0].Prelim && pages[0].Label == "", $"volume {v.Number}: cover first, no number");
                T.True(pages.Count(p => p.Prelim) >= 2, $"volume {v.Number}: cover + contents");
                var text = pages.Where(p => !p.Prelim).ToList();
                T.True(text.Count <= 10, $"volume {v.Number}: {text.Count} pages of text");
                // each later volume starts at a chapter heading
                if (v.Number > 1)
                {
                    var first = text[0].Lines.First(l => l.Paragraph >= 0 && l.Spans.Count > 0);
                    T.True(first.ToString().Trim('⠀').Length > 0 && first.ToString().StartsWith("⠀"), "chapter heading centred at the volume start");
                }
            }
            // numbers run on through the volumes (no restart)
            var nums = d.Pages.Where(p => !p.Prelim).Select(p => p.Number).ToList();
            T.True(nums.SequenceEqual(Enumerable.Range(1, nums.Count)), "text pages numbered 1…n");
            T.True(d.Pages.Where(p => p.Prelim && p.Label.Length > 0).All(p => p.Label.StartsWith("ก")), "prelim pages ก2…");
        });

        t.Test("contents: heading, guide dots, braille page number at the right", () =>
        {
            var e = new BrailleEngine(P(new BookOptions { Contents = true }), seg);
            var d = e.Translate(Book(3, 8)).Document;
            var toc = d.Pages.First(p => p.Prelim);
            var rows = toc.Lines.Select(l => l.ToString()).Where(l => l.Contains('⠐')).ToList();
            T.Eq(3, rows.Count);
            T.True(rows.All(r => r.Length <= 30), "fits the line");
            // the third chapter's page number equals the page its heading is on
            var chapter3 = d.Pages.First(p => !p.Prelim && p.Lines.Any(l => l.Paragraph >= 0 && e.Translate("# บทที่ 3 เรื่องของแมว").Document.AllLines
                .Any(h => h.ToString().Trim('⠀').Length > 0 && l.ToString().Trim('⠀') == h.ToString().Trim('⠀'))));
            T.True(rows[2].EndsWith(e.PageNumberCells(chapter3.Number)), "page number of chapter 3");
        });

        t.Test("restart numbers, transcriber's notes, restart per volume", () =>
        {
            var e = new BrailleEngine(P(new BookOptions { VolumePages = 6, RestartNumbers = true, Note = "หนังสือเล่มนี้ถอดจากฉบับพิมพ์ปี 2568" }), seg);
            var d = e.Translate(Book(4, 16)).Document;
            T.True(d.Volumes.Count >= 2, "volumes");
            foreach (var v in d.Volumes)
                T.Eq(1, d.Pages.Skip(v.FirstPage).Take(v.PageCount).First(p => !p.Prelim).Number);
            T.True(d.Pages[0].Prelim, "notes page in volume 1");
            T.True(!d.Pages.Skip(d.Volumes[1].FirstPage).First().Prelim, "no notes in volume 2");
        });

        t.Test("check before printing: untranslatable character, print pages out of order, contents without headings", () =>
        {
            var e = new BrailleEngine(P(new BookOptions { Contents = true }) with { MarkdownHeadings = false, Format = FormatMode.Original }, seg);
            var r = e.Translate("[[หน้า 5]]\nแมว ☃\n[[หน้า 3]]\nหมา");
            var issues = Proofing.Check(r, e.Profile);
            T.True(issues.Any(i => i.Kind == "Undefined" && i.Message.Contains("☃")), string.Join("|", issues));
            T.True(issues.Any(i => i.Kind == "PrintPage"), "print page order");
            T.True(issues.Any(i => i.Kind == "Contents"), "contents without headings");
            var clean = Proofing.Check(new BrailleEngine(P(new BookOptions()), seg).Translate("แมวกินปลา"), P(new BookOptions()));
            T.Eq(0, clean.Count);
        });
    }
}
