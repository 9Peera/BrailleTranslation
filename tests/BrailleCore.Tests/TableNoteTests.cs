using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Segmentation;

/// <summary>Tables (Markdown and Word regions) and footnotes.</summary>
static class TableNoteTests
{
    public static void Run(T t, ThaiSegmenter seg)
    {
        BrailleEngine E(int width, TableStyle ts = TableStyle.Auto, NotePlacement np = NotePlacement.Paragraph, bool markdown = false) =>
            new(new BrailleProfile { Table = "th-g1.utb", CellsPerLine = width, LinesPerPage = 25, Tables = ts, Notes = np, MarkdownHeadings = markdown }, seg);
        const string md = "| ชื่อ | คะแนน |\n|---|---|\n| แมว | 80 |\n| หมา | 95 |\nหลังตาราง";

        t.Test("Markdown table → [[ตาราง n]] of the same length; text after it keeps its place", () =>
        {
            var (text, tables) = Tables.Extract(md);
            T.Eq(md.Length, text.Length);
            T.Eq(1, tables.Count);
            T.True(tables[0].HeaderRow && tables[0].Rows.Count == 3 && tables[0].Rows[1][0] == "แมว", "rows");
            T.True(text.StartsWith("[[ตาราง 1]]") && text.EndsWith("\nหลังตาราง"), text);
        });

        t.Test("table in columns when it fits, listed when too wide or asked", () =>
        {
            var cols = E(30).Translate(md).Document;
            var rows = cols.AllLines.Where(l => l.IsTable).Select(l => l.ToString()).ToList();
            T.Eq(4, rows.Count);                          // heading, rule of dots 2-5, two rows
            T.True(rows[1].Trim('⠀').All(c => c == '⠒' || c == '⠀'), "rule under the headings");
            int col2 = rows[0].IndexOf('⠀', rows[0].IndexOf('⠀') + 0);
            T.True(rows.Skip(2).All(r => r.Length <= 30), "fits");
            var listed = E(30, TableStyle.Listed).Translate(md).Document.AllLines.Where(l => l.IsTable).Select(l => l.ToString()).ToList();
            T.True(listed.Count == 4 && listed[1].StartsWith("⠀⠀") && listed[3].StartsWith("⠀⠀"), string.Join("|", listed));
            var narrow = E(10).Translate(md).Document.AllLines.Where(l => l.IsTable).ToList();
            T.True(narrow.All(l => l.Length <= 10), "listed when the columns do not fit");
            // text after the table is a paragraph of its own
            T.True(cols.AllLines.Last().Spans.Count > 0, "text after");
        });

        t.Test("Word table regions: cells by offset, region replaced", () =>
        {
            const string word = "ก่อน\nชื่อ\n\nอายุ\n\n\nแมว\n\n3\n\n\nหลัง";
            // cells: "ชื่อ"(5,4) "อายุ"(11,4) / "แมว"(18,3) "3"(23,1)
            var region = new TableRegion(5, 22, new List<IReadOnlyList<TableCellSpan>>
            {
                new List<TableCellSpan> { new(5, 4), new(11, 4) }, new List<TableCellSpan> { new(18, 3), new(23, 1) },
            });
            var (text, tables) = Tables.Extract(word, new[] { region });
            T.Eq(word.Length, text.Length);
            T.Eq("แมว", tables[0].Rows[1][0]);
            var d = E(30).Translate(word, null, null, new[] { region }).Document;
            T.Eq(3, d.AllLines.Count(l => l.IsTable));
            T.True(d.AllLines.First().Spans.Count > 0 && d.AllLines.Last().Spans.Count > 0, "text before and after");
        });

        t.Test("footnotes: reference in the text, note after the paragraph / chapter / end / inline", () =>
        {
            const string text = "# บทที่ 1\nแมว[[เชิงอรรถ หนึ่ง]]กินปลา\nสอง\n# บทที่ 2\nสาม";
            string Cells(NotePlacement np) => string.Join("\n", E(30, np: np, markdown: true).Translate(text).Document.AllLines.Select(l => l.ToString()));
            var refCells = E(30).PrintNumberCells("(1)");
            var para = E(30, np: NotePlacement.Paragraph, markdown: true).Translate(text).Document.AllLines.ToList();
            int note = para.FindIndex(l => l.IsNote && l.ToString().StartsWith("⠀⠀⠀⠀"));
            int two = para.FindIndex(l => l.ToString().Contains(E(30).Translate("สอง").Document.AllLines.First().ToString().Trim('⠀')));
            T.True(note > 0 && note < two, "note before the next paragraph");
            T.True(para[note - 1].ToString().Contains(refCells), "reference (1) in the paragraph");
            var end = E(30, np: NotePlacement.End, markdown: true).Translate(text).Document.AllLines.ToList();
            T.True(end.FindLastIndex(l => l.IsNote) == end.Count - 1, "notes at the end");
            var inline = Cells(NotePlacement.Inline);
            T.True(!inline.Contains("\n⠀⠀⠀⠀⠐⠣"), "no separate note line");
            var word = E(30).Translate("แมวกินปลา ทุกวัน", null, null, null, new[] { (3, "จากแม่กลอง") }).Document.AllLines.ToList();
            T.True(word.Any(l => l.IsNote && l.ToString().StartsWith("⠀⠀⠀⠀")), "Word footnote by offset");
        });
    }
}
