using System.Text;
using System.Xml.Linq;
using ThaiBraille.Core;
using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;
using ThaiBraille.Core.Translation;

// Dependency-free test runner (NuGet/xUnit not required). Exit code = number of failed tests.
Console.OutputEncoding = Encoding.UTF8;
var t = new T();
var seg = ThaiSegmenter.LoadDefault();
BrailleEngine Eng(string table = "th-g1.utb", int width = 10_000, int indent = 0, bool space = false) =>
    new(new BrailleProfile { Table = table, CellsPerLine = width, ParagraphIndent = indent, SpaceBetweenThaiWords = space }, seg);
string Cells(TranslationResult r) => string.Concat(r.Tokens.Select(k => k.Cells));
string Raw(string table, string text) => Louis.Translate(BrailleEngine.ResolveTable(table), text).Cells;
var tables = new[] { "th-g0.utb", "th-g1.utb", "th-g2.ctb" };

// ---------- cells & helpers ----------
t.Test("dots ↔ Unicode braille round trip", () =>
{
    T.Eq("⠛⠥⠀", BrailleCells.FromDots("1245-136-0"));
    T.Eq("1245-136-0", BrailleCells.ToDots("⠛⠥⠀"));
    for (int i = 0; i < 256; i++) { var c = ((char)(0x2800 + i)).ToString(); T.Eq(c, BrailleCells.FromDots(BrailleCells.ToDots(c))); }
});
t.Test("six-key chords F D S J K L", () =>
{
    T.Eq('⠛', BrailleCells.FromChord("FDJK"));
    T.Eq('⠤', BrailleCells.FromChord("sl"));
    T.Eq("จุด 1 2 4 5", BrailleCells.Speak('⠛'));
    T.Throws(() => BrailleCells.FromChord("X"));
});
t.Test("BRF table matches liblouis en-us-brf.dis for all 64 cells", () =>
{
    var map = new Dictionary<int, HashSet<char>>();
    foreach (var line in File.ReadLines(DataPaths.Table("en-us-brf.dis")))
    {
        var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 3 || p[0] != "display") continue;
        string ch = p[1] switch { "\\s" => " ", "\\\\" => "\\", _ => p[1] };
        if (ch.StartsWith("\\x")) ch = ((char)Convert.ToInt32(ch[2..], 16)).ToString();
        if (ch.Length != 1) continue;
        int bits = p[2] == "0" ? 0 : p[2].Sum(d => 1 << (d - '1'));
        if (bits < 64) (map.TryGetValue(bits, out var s) ? s : map[bits] = new()).Add(char.ToUpperInvariant(ch[0]));
    }
    for (int b = 0; b < 64; b++) T.True(map[b].Contains(BrailleAscii.Table[b]), $"pattern {b}");
});

// ---------- normalization ----------
t.Test("normalizer repairs Thai typing/PDF problems and keeps a source map", () =>
{
    var n = ThaiNormalizer.Normalize("นํ้ากา​ก");
    T.Eq("น้ำก่าก", n.Text);          // นํ้า → น้ำ, PUA tone → ่
    T.Eq(n.Text.Length, n.SourceIndex.Length);
    T.True(n.HintBreaks.Contains(6), "ZWSP kept as break hint");
    T.Eq(6, n.SourceIndex[5]);                       // า after the PUA tone maps back to input index 6
    T.Eq("แม", ThaiNormalizer.Normalize("เเม").Text);
    T.Eq("a\nb", ThaiNormalizer.Normalize("a\r\nb").Text);
});

// ---------- segmentation ----------
t.Test("disputed segmentation flags both words (ถูก|วาง vs ถู|กวาง)", () =>
{
    var s = Eng().Translate("ถูกวาง").Segments;
    T.Eq("ถูก|วาง", CorpusRunner.Joined(s));
    T.True(s.All(x => x.Flags.HasFlag(ReviewFlag.SegmentationDisputed)), "both flagged");
});
t.Test("granularity difference is not a dispute (คน|ขับ|รถ vs คนขับรถ)", () =>
{
    var s = Eng().Translate("คนขับรถ").Segments;
    T.True(s.All(x => x.Flags == ReviewFlag.None), CorpusRunner.Joined(s));
});
t.Test("domain dictionary word is kept whole", () =>
    T.Eq("ผู้พิการทางการเห็น", CorpusRunner.Joined(Eng().Translate("ผู้พิการทางการเห็น").Segments)));
t.Test("syllable break points exist for long words", () =>
{
    var w = Eng().Translate("พระราชดำเนิน").Segments.Single(x => x.IsThaiWord);
    T.True(w.InnerBreaks.Length >= 2, string.Join(",", w.InnerBreaks));
    foreach (var b in w.InnerBreaks) T.True(ThaiChars.IsClusterBoundary(w.Text, b), $"cluster boundary {b}");
});

// ---------- translation ----------
var sentences = new[]
{
    "คนขับรถกำลังวางแผนเดินทางไปกรุงเทพมหานคร, นักเรียนตาบอดอ่านหนังสือเบรลล์ที่ศูนย์การศึกษาพิเศษ",
    "หนังสือ, ปากกา; และสมุด", "ปี ๒๕๖๙ มีนักเรียน 120 คน", "Thai braille ภาษาไทย", "น้ำท่วมถนนหลายสาย",
    "เด็กๆ เล่นฟุตบอลกันที่สนาม", "สมเด็จพระเจ้าอยู่หัวเสด็จพระราชดำเนิน (ข่าว)",
    "โดยเฉพาะอย่างยิ่งนักเรียนตาบอด", "ความสำคัญของการศึกษา กล่าวคือทุกคนเรียนได้",
};
t.Test("word boundaries do not change braille: output equals continuous liblouis (all tables)", () =>
{
    foreach (var tb in tables)
        foreach (var s in sentences)
            T.Eq(Raw(tb, s), Cells(Eng(tb).Translate(s)), $"[{tb}] {s}");
});
t.Test("phrase contractions spanning several words stay intact and unbreakable", () =>
{
    var r = Eng("th-g2.ctb", 6, 0).Translate("โดยเฉพาะอย่างยิ่ง");
    T.Eq(Raw("th-g2.ctb", "โดยเฉพาะอย่างยิ่ง"), Cells(r));
    T.True(r.Tokens.Skip(1).Where(k => k.Source.IsThaiWord).All(k => k.GlueToPrevious), "words inside the contraction are glued");
});
t.Test("space-between-words option inserts one blank cell per Thai word join", () =>
{
    var r = Eng(space: true).Translate("ไปกินข้าว");
    T.Eq(Raw("th-g1.utb", "ไป กิน ข้าว"), Cells(r));
});
t.Test("clean cut handles reordered Thai vowels (เจ้า → จ, เ–า, ้)", () =>
{
    // cells: ⠹⠗⠁ (พระ: sources 0,1,2) then ⠚⠖⠲ with sources 4,3,5 (จ, เ, ้)
    T.Eq(3, BrailleTranslatorProbe.Cut(new[] { 0, 1, 2, 4, 3, 5 }, 3));
    T.Eq(-1, BrailleTranslatorProbe.Cut(new[] { 0, 3, 1, 4 }, 2)); // interleaved: no clean cut
});

// ---------- layout ----------
t.Test("lines never exceed width and never split a word except at syllables", () =>
{
    var text = string.Join(" ", sentences);
    foreach (var tb in tables)
        foreach (var width in new[] { 8, 12, 20, 32, 40 })
        {
            var r = Eng(tb, width, 2).Translate(text);
            foreach (var line in r.Document.AllLines) T.True(line.Length <= width, $"[{tb}/{width}] line {line.Length}");
            // Words are cut only at syllable breaks (LongWordSplits), never blindly (HardSplits).
            T.Eq(0, r.Document.HardSplits, $"[{tb}/{width}] hard splits");
            // All braille is laid out exactly once: concatenated lines (minus indent/spaces) equal the tokens.
            string Strip(string x) => x.Replace("\u2800", "");
            T.Eq(Strip(string.Concat(r.Tokens.Select(k => k.Cells))), Strip(string.Concat(r.Document.AllLines.Select(l => l.ToString()))), $"[{tb}/{width}] content");
        }
});
t.Test("pagination and review marks (dots 7–8 only on display, never in BRF)", () =>
{
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 10, LinesPerPage = 3 }, seg);
    var r = e.Translate(string.Join(" ", Enumerable.Repeat("ถูกวาง น้ำท่วม", 6)));
    T.True(r.Document.Pages.Count >= 2, "pages");
    T.True(r.Document.Pages.All(p => p.Lines.Count <= 3), "lines per page");
    var marked = string.Concat(r.Document.Render(true));
    T.True(marked.Any(c => (c & 0xC0) == 0xC0 && c >= 0x2800), "dots 7-8 present in preview");
    var brf = BrailleWriters.ToBrf(r.Document);
    T.True(brf.All(c => c is '\r' or '\n' or '\f' || (c >= ' ' && c < 0x7F)), "BRF is plain ASCII");
    T.True(brf.Contains("\r\n") && brf.Contains('\f'), "CRLF + form feed");
});
t.Test("routing: every cell maps back to the original text", () =>
{
    var input = "ไปกินข้าว\r\nที่บ้าน";
    var r = Eng(width: 40, indent: 0).Translate(input);
    foreach (var line in r.Document.AllLines)
        foreach (var span in line.Spans)
        {
            int orig = r.OriginalIndex(span.SourceStart);
            T.True(orig >= 0 && orig < input.Length, "mapped");
            T.Eq(r.Normalized.Text[span.SourceStart], input[orig]);
        }
});
t.Test("PEF is well-formed with one row per line", () =>
{
    var r = Eng(width: 12).Translate("นักเรียนตาบอดอ่านหนังสือเบรลล์");
    var x = XDocument.Parse(BrailleWriters.ToPef(r.Document, "test"));
    XNamespace ns = "http://www.daisy.org/ns/2008/pef";
    T.Eq(r.Document.AllLines.Count(), x.Descendants(ns + "row").Count());
    T.Eq("12", x.Descendants(ns + "volume").Single().Attribute("cols")!.Value);
});

t.Test("markdown headings: centred, blank line before, routing maps past the # marker", () =>
{
    var input = "ข้อความแรก\n# หัวเรื่อง\nเนื้อหา";
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 30, MarkdownHeadings = true }, seg);
    var r = e.Translate(input);
    T.Eq(ParagraphStyle.Heading1, r.Styles[1]);
    var lines = r.Document.AllLines.ToList();
    T.True(lines[1].Fixed && lines[1].Length == 0, "blank line before heading");
    var head = lines[2];
    int lead = head.ToString().Length - head.ToString().TrimStart('⠀').Length;
    int len = head.ToString().Trim('⠀').Length;
    T.True(Math.Abs(lead - (30 - len) / 2) <= 0, $"centred lead={lead} len={len}");
    T.Eq(input.IndexOf("หัว", StringComparison.Ordinal), r.OriginalIndex(head.Spans[0].SourceStart));
});
t.Test("page numbers in braille on every page, body lines reduced by one", () =>
{
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 12, LinesPerPage = 4, PageNumbers = PageNumberPosition.BottomRight }, seg);
    var r = e.Translate(string.Join(" ", Enumerable.Repeat("น้ำท่วมถนน", 10)));
    T.True(r.Document.Pages.Count >= 2, "pages");
    foreach (var p in r.Document.Pages)
    {
        T.Eq(4, p.Lines.Count);
        T.True(p.Lines[^1].IsPageNumber, "last line is page number");
        T.True(p.Lines[^1].ToString().EndsWith(e.PageNumberCells(p.Number)), "number right-aligned");
        T.True(p.Lines[^1].Length <= 12, "fits");
    }
    T.Eq(Raw("th-g1.utb", "12"), e.PageNumberCells(12));
});

t.Test("print page references: change line, top corner, both; markers never translated; routing kept", () =>
{
    const string text = "หน้าแรกของหนังสือ มีข้อความสั้นๆ\n[[หน้า 2]]\nเริ่มหน้าสอง แล้วเปลี่ยนกลางย่อหน้า [[หน้า 3]] ต่อในหน้าสาม";
    var dash = BrailleCells.FromDots("36")[0];
    BrailleEngine E(PrintPagePosition m) => new(new BrailleProfile { CellsPerLine = 20, LinesPerPage = 5, PageNumbers = PageNumberPosition.TopRight, PrintPages = m }, seg);
    var line = E(PrintPagePosition.Line); var rl = line.Translate(text);
    var seps = rl.Document.AllLines.Where(l => l.IsPrintPage).ToList();
    T.Eq(2, seps.Count);
    T.True(seps[0].ToString().StartsWith(new string(dash, 3)) && seps[0].ToString().EndsWith(line.PrintNumberCells("2")), "dots 3-6 then the number");
    T.True(seps.All(l => l.Length == 20), "full width");
    T.True(!rl.Document.AllLines.Any(l => l.ToString().Contains(line.TranslateWordRaw("[["))), "marker text not translated");
    T.True(rl.Document.AllLines.Where(l => l.Spans.Count > 0).All(l => l.Spans.All(sp => sp.SourceLength == 0 || text[rl.OriginalIndex(sp.SourceStart)] != '[')), "spans point at text, not markers");
    var after = rl.Document.AllLines.SkipWhile(l => !(l.IsPrintPage && l.PrintPage == "3")).Skip(1).First();
    T.Eq('ต', text[rl.OriginalIndex(after.Spans.First(sp => sp.SourceLength > 0).SourceStart)]);

    var corner = E(PrintPagePosition.TopCorner).Translate(text);
    T.True(!corner.Document.AllLines.Any(l => l.IsPrintPage), "no change lines in corner mode");
    var p2 = corner.Document.Pages[1].Lines[0];
    T.True(p2.ToString().StartsWith(line.PrintNumberCells("3")) && p2.ToString().EndsWith(line.PageNumberCells(2)), "print page at left, braille page at right: " + p2);
    T.True(!corner.Document.Pages[0].Lines[0].ToString().StartsWith(BrailleCells.FromDots("3456")), "no print page before the first marker");

    var tl = new BrailleEngine(new BrailleProfile { CellsPerLine = 20, LinesPerPage = 5, PageNumbers = PageNumberPosition.TopLeft, PrintPages = PrintPagePosition.TopCorner }, seg).Translate(text);
    var head2 = tl.Document.Pages[1].Lines[0].ToString();
    T.True(head2.StartsWith(line.PageNumberCells(2)) && head2.EndsWith(line.PrintNumberCells("3")) && head2.Length == 20, "braille page top left, print page top right: " + head2);
    var both = E(PrintPagePosition.Both).Translate(text);
    T.True(both.Document.Pages.All(pg => pg.Lines.Skip(1).FirstOrDefault()?.IsPrintPage != true), "change line left out at the top of a braille page");
    foreach (var pg in rl.Document.Pages.Take(rl.Document.Pages.Count - 1)) T.True(!pg.Lines[^1].IsPrintPage, "change line not last on a page");
    var none = E(PrintPagePosition.None).Translate(text);
    T.True(!none.Document.AllLines.Any(l => l.IsPrintPage || l.PrintPage != null), "None ignores markers");
});

t.Test("margins: top lines, left cells, right and bottom kept free; page size unchanged", () =>
{
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 20, LinesPerPage = 8, MarginTop = 2, MarginBottom = 1, MarginLeft = 3, MarginRight = 2, PageNumbers = PageNumberPosition.BottomRight }, seg);
    var r = e.Translate(string.Join(" ", Enumerable.Repeat("น้ำท่วมถนน", 12)));
    T.Eq(20, r.Document.CellsPerLine); T.Eq(8, r.Document.LinesPerPage);
    foreach (var p in r.Document.Pages)
    {
        T.True(p.Lines.Count <= 8 - 1, "bottom margin kept free");
        T.True(p.Lines[0].Length == 0 && p.Lines[1].Length == 0, "two blank lines at the top");
        foreach (var l in p.Lines.Where(l => l.Length > 0))
        {
            T.True(l.ToString().StartsWith(new string(BrailleCells.Blank, 3)), "left margin");
            T.True(l.Length <= 20 - 2, "right margin: " + l.Length);
            foreach (var sp in l.Spans) T.True(sp.CellStart >= 3, "spans shifted");
        }
    }
    T.Throws(() => new BrailleEngine(new BrailleProfile { CellsPerLine = 20, MarginLeft = 8, MarginRight = 8 }, seg).Translate("ก"));
});

t.Test("auto format: spaces, joined lines, paragraphs at cell 3, short lines and lists at cell 1, headings kept with text", () =>
{
    var B = BrailleCells.Blank;
    BrailleEngine E(FormatMode m, int lines = 40, string? head = null, IReadOnlyList<FormatOverride>? ov = null) => new(new BrailleProfile
    {
        CellsPerLine = 30, LinesPerPage = lines, Format = m, RunningHead = head, PageNumbers = PageNumberPosition.TopLeft,
        FormatOverrides = ov ?? Array.Empty<FormatOverride>(),
    }, seg);
    // spaces: runs collapse, none before , or after (
    var sp = E(FormatMode.Auto).Translate("แมว    กิน   ปลา ( ทู ) ,และ");
    T.True(!sp.Document.AllLines.Any(l => l.ToString().TrimStart(B).Contains(new string(B, 2))), "one blank between words");
    T.True(sp.FormatStats.SpacesCollapsed >= 3, "counted");
    var orig = E(FormatMode.Original).Translate("แมว    กิน");
    T.True(orig.Document.AllLines.Any(l => l.ToString().Contains(new string(B, 3))), "original mode keeps spaces");

    // wrapped text joins into paragraphs; blank lines go; nothing between paragraphs
    var wrappedText = string.Join("\n", new[]
    {
        "นักเรียนตาบอดในโรงเรียนสอนคนตาบอดเรียนอักษรเบรลล์ตั้งแต่ชั้นอนุบาล",
        "ครูใช้แผ่นฝึกและเครื่องพิมพ์อักษรเบรลล์ช่วยให้นักเรียนอ่านได้เร็วขึ้น",
        "จนสามารถอ่านหนังสือเรียนได้เองในชั้นประถมศึกษาปีที่หนึ่ง",
        "", "", "",
        "ห้องสมุดของโรงเรียนมีหนังสืออักษรเบรลล์หลายร้อยเล่มให้นักเรียนยืมอ่าน",
        "ทั้งนิทาน หนังสือความรู้ และหนังสือเรียนครบทุกวิชาทุกระดับชั้นเรียน",
        "นักเรียนยืมได้ครั้งละสามเล่ม",
    });
    var wr = E(FormatMode.Auto).Translate(wrappedText);
    T.Eq(4, wr.FormatStats.LinesJoined);
    var body = wr.Document.AllLines.Where(l => l.Spans.Count > 0).ToList();
    var starts = body.Where(l => l.ToString().StartsWith(new string(B, 2)) && !l.ToString().StartsWith(new string(B, 3))).ToList();
    T.Eq(2, starts.Count);
    T.True(body.Count(l => !l.ToString().StartsWith(B.ToString())) == body.Count - 2, "runovers at cell 1");
    T.True(!wr.Document.AllLines.Any(l => l.Spans.Count == 0 && !l.IsPageNumber && l.Length == 0 && wr.Document.AllLines.ToList().IndexOf(l) > 1), "no blank lines between paragraphs");
    T.True(wr.FormatReview.Any(f => f.Flag == "FormatJoined"), "joins listed for review");
    // one paragraph per line (lines of all lengths) is never joined
    var one = E(FormatMode.Auto).Translate("สั้น\nย่อหน้าที่ยาวมากกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกกก\nอีกบรรทัด\nบรรทัดที่สี่ยาวกว่าเดิมเล็กน้อยนะครับ");
    T.Eq(0, one.FormatStats.LinesJoined);

    // lists: first line at cell 1, runovers at cell 3, nested items two cells in
    var li = E(FormatMode.Auto).Translate("รายการ:\n1. อ่านหนังสือได้ด้วยตนเองโดยไม่ต้องพึ่งผู้อื่นทุกครั้งเลย\n2. เขียนได้\n  - จดเลขโทรศัพท์");
    var liLines = li.Document.AllLines.Where(l => l.Spans.Count > 0).Select(l => l.ToString()).ToList();
    T.True(!liLines[0].StartsWith(B.ToString()), "short line at cell 1: " + liLines[0]);
    T.True(!liLines[1].StartsWith(B.ToString()) && liLines[2].StartsWith(new string(B, 2)) && !liLines[2].StartsWith(new string(B, 3)), "list 1-3");
    T.True(liLines[^1].StartsWith(new string(B, 2)) && !liLines[^1].StartsWith(new string(B, 3)), "nested item at cell 3");
    T.Eq(3, li.FormatStats.ListItems);

    // headings: บทที่ centred, numbered section at cell 5, never alone at the foot of a page
    var hd = E(FormatMode.Auto, lines: 6).Translate("บทที่ 1 เริ่มต้น\n\nย่อหน้าแรกของบทที่ยาวพอสมควรจนต้องขึ้นบรรทัดใหม่ในอักษรเบรลล์\nย่อหน้าสองสั้น\n\n1.1 หัวข้อย่อย\n\nเนื้อหาของหัวข้อย่อย");
    var h2 = hd.Document.AllLines.First(l => l.Spans.Count > 0 && hd.Styles[l.Paragraph] == ParagraphStyle.Heading2);
    T.True(h2.ToString().StartsWith(new string(B, 4)) && !h2.ToString().StartsWith(new string(B, 5)), "heading 2 at cell 5");
    foreach (var pg in hd.Document.Pages.Take(hd.Document.Pages.Count - 1))
    {
        var last = pg.Lines.LastOrDefault(l => l.Spans.Count > 0);
        T.True(last == null || !(hd.Styles[last.Paragraph] is ParagraphStyle.Heading1 or ParagraphStyle.Heading2), "heading not last on a page");
    }
    T.True(hd.FormatReview.Count(f => f.Flag == "FormatHeading") == 2, "guessed headings listed");

    // corrections: a guessed heading made a plain paragraph; a line joined back
    var ov = E(FormatMode.Auto, ov: new[] { new FormatOverride(AutoFormatter.KeyOf("บทที่ 1 เริ่มต้น"), "body") }).Translate("บทที่ 1 เริ่มต้น\n\nเนื้อหา");
    T.Eq(ParagraphStyle.Body, ov.Styles[0]);
    var jn = E(FormatMode.Auto, ov: new[] { new FormatOverride("บรรทัดสอง", "join") }).Translate("บรรทัดหนึ่ง\nบรรทัดสอง");
    T.Eq(1, jn.FormatStats.LinesJoined);

    // routing still points at the original text
    var src = "แมว    กิน\n\n\nปลา";
    var rt = E(FormatMode.Auto).Translate(src);
    foreach (var l in rt.Document.AllLines) foreach (var spn in l.Spans.Where(x => x.SourceLength > 0))
        T.True(" \n".IndexOf(src[rt.OriginalIndex(spn.SourceStart)]) < 0, "span on text");
});

t.Test("running head: centred between the page numbers, wraps on the same centre, off on page 1, marker changes it", () =>
{
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 30, LinesPerPage = 6, PageNumbers = PageNumberPosition.TopLeft, RunningHead = "เรื่องเล่า" }, seg);
    var text = string.Join("\n", Enumerable.Range(1, 12).Select(i => "ย่อหน้าที่ " + i + " มีข้อความพอสมควร"));
    var r = e.Translate(text);
    T.True(!r.Document.Pages[0].Lines[0].IsHeader, "no running head on page 1");
    var top = r.Document.Pages[1].Lines[0];
    T.True(top.IsHeader && top.ToString().StartsWith(e.PageNumberCells(2)), "running head with the page number");
    var cells = top.ToString();
    var head = e.HeaderLines("เรื่องเล่า", 30)[0];
    int at = cells.IndexOf(head);
    T.True(at > 0 && Math.Abs(at + head.Length / 2.0 - 15) <= 1, "centred: " + cells);

    var longHead = "คู่มือการใช้งานโปรแกรมแปลอักษรเบรลล์ภาษาไทยฉบับสมบูรณ์สำหรับครู";
    var r2 = new BrailleEngine(new BrailleProfile { CellsPerLine = 30, LinesPerPage = 8, PageNumbers = PageNumberPosition.TopLeft, RunningHead = longHead, RunningHeadFirstPage = true }, seg).Translate(text);
    var heads = r2.Document.Pages[0].Lines.TakeWhile(l => l.IsHeader).ToList();
    T.True(heads.Count >= 2, "long head wraps");
    var centres = heads.Select(l => { var c = l.ToString(); int a = c.Length - c.TrimStart(BrailleCells.Blank).Length; if (l == heads[0]) { var t2 = c[2..].TrimStart(BrailleCells.Blank); a = c.Length - t2.Length; c = t2; } else c = c.Trim(BrailleCells.Blank); return a + c.TrimEnd(BrailleCells.Blank).Length / 2.0; }).ToList();
    T.True(centres.All(x => Math.Abs(x - centres[0]) <= 1.5), "same centre: " + string.Join(",", centres));
    T.True(heads.Skip(1).All(l => l.ToString().Trim(BrailleCells.Blank).Length <= 30 - 2 * (e.PageNumberCells(1).Length + 2)), "same width as the first line");

    var r3 = e.Translate("ก\n[[หัวกระดาษ บทที่สอง]]\n" + text);
    T.True(r3.Document.Pages.Skip(1).Any(p => p.Lines[0].ToString().Contains(e.HeaderLines("บทที่สอง", 30)[0])), "marker changes the running head");
});

// ---------- corrections ----------
string NewDb() => Path.Combine(Path.GetTempPath(), $"tbs-test-{Guid.NewGuid():N}.db");
t.Test("braille correction applies to whole word only (ตาก ≠ ตากลม)", () =>
{
    using var st = new CorrectionStore(NewDb());
    st.Add(new CorrectionRule { Kind = RuleKind.Braille, Source = "ตาก", Result = BrailleCells.FromDots("2345-16-1245"), Table = "th-g1.utb" });
    var r = Eng().Translate("ตาก ตากลม", RuleSet.Build("th-g1.utb", st.All()));
    T.Eq("⠞⠡⠛" + "⠀" + Raw("th-g1.utb", "ตากลม"), Cells(r));
    T.Eq(1, r.AppliedRuleIds.Count);
});
t.Test("text correction fixes OCR word and segmentation rule splits words", () =>
{
    using var st = new CorrectionStore(NewDb());
    st.Add(new CorrectionRule { Kind = RuleKind.Text, Source = "หนังสื", Result = "หนังสือ" });
    st.Add(new CorrectionRule { Kind = RuleKind.Text, Source = "ทางการได้ยิน", Result = "ทาง|การ|ได้ยิน" });
    var rules = RuleSet.Build("th-g1.utb", st.All());
    T.Eq(Raw("th-g1.utb", "อ่านหนังสือ"), Cells(Eng().Translate("อ่านหนังสื", rules)));
    var s = Eng().Translate("คนพิการทางการได้ยิน", rules).Segments;
    T.Eq("คน|พิการ|ทาง|การ|ได้ยิน", CorpusRunner.Joined(s));
});
t.Test("rule precedence: once > document > user > organisation; pending/other-table ignored", () =>
{
    CorrectionRule R(RuleScope sc, string dots, RuleStatus st = RuleStatus.Active, string table = "th-g1.utb") =>
        new() { Kind = RuleKind.Braille, Source = "คำ", Result = BrailleCells.FromDots(dots), Scope = sc, Status = st, Table = table };
    var set = RuleSet.Build("th-g1.utb",
        new[] { R(RuleScope.Organization, "1") }, new[] { R(RuleScope.User, "2") }, new[] { R(RuleScope.Document, "3") });
    T.Eq("⠄", set.Rules.Single().Result);
    set = RuleSet.Build("th-g1.utb", new[] { R(RuleScope.Organization, "1"), R(RuleScope.Once, "4", RuleStatus.PendingApproval), R(RuleScope.User, "5", table: "th-g2.ctb") });
    T.Eq("⠁", set.Rules.Single().Result);
});
t.Test("store replaces old rule, keeps history, exports and imports", () =>
{
    var path = NewDb();
    using var st = new CorrectionStore(path);
    var a = st.Add(new CorrectionRule { Kind = RuleKind.Braille, Source = "ตาก", Result = "⠁", Table = "th-g1.utb", CreatedBy = "t" });
    var b = st.Add(new CorrectionRule { Kind = RuleKind.Braille, Source = "ตาก", Result = "⠃", Table = "th-g1.utb", CreatedBy = "t" });
    T.Eq(1, st.All().Count);
    T.Eq(RuleStatus.Disabled, st.Get(a.Id)!.Status);
    T.True(st.History(a.Id).Any(h => h.Action == "replaced"), "history");
    st.RecordUses(new[] { b.Id, b.Id });
    T.Eq(2L, st.Get(b.Id)!.Uses);
    var json = Path.ChangeExtension(path, ".json");
    st.ExportJson(json);
    using var st2 = new CorrectionStore(NewDb());
    T.Eq(1, st2.ImportJson(json));
    T.Eq("⠃", st2.All().Single().Result);
    T.Throws(() => st.Add(new CorrectionRule { Kind = RuleKind.Braille, Source = "สอง คำ", Result = "⠁" }));
    T.Throws(() => st.Add(new CorrectionRule { Kind = RuleKind.Braille, Source = "คำ", Result = "abc" }));
});

// ---------- service + C# client over a real named pipe ----------
t.Test("service over named pipe: C# client translate, routing offsets, corrections, errors", () =>
{
    var pipe = "tbs-test-" + Guid.NewGuid().ToString("N")[..8];
    var db = NewDb();
    using var svc = new ThaiBraille.Core.Service.CoreService(seg, db);
    var server = Task.Run(() => svc.ServePipeAsync(pipe));
    using var client = new ThaiBraille.Client.BrailleCoreClient(pipe, connectTimeoutMs: 5000);
    var info = client.Info();
    T.Eq("3.39.0", (string)info["liblouis"]);

    var text = "ไปกินข้าว\r\nที่บ้าน ถูกวาง";
    var r = client.Translate(text, new ThaiBraille.Client.BrailleProfileOptions { Table = "th-g2.ctb", Width = 12, Indent = 0 }, outputs: new[] { "brf", "pef" });
    T.Eq(Raw("th-g2.ctb", "ไปกินข้าว"), r.Pages[0].Lines[0].Cells.Trim('\u2800'));
    foreach (var line in r.Pages.SelectMany(p => p.Lines))
        foreach (var span in line.Spans)
            T.True(span.Start >= 0 && span.Start + span.Length <= text.Length, "span inside original text");
    var wordAt = r.Pages[0].Lines[1].SourceAt(0);
    T.Eq(text.IndexOf("ที่", StringComparison.Ordinal), wordAt);
    T.Eq(2, r.Review.Count);
    T.True(r.Brf!.Contains("\r\n") && r.Pef!.Contains("<pef"), "outputs");

    var added = client.AddBrailleCorrection("ตาก", "2345-16-1245", "th-g1.utb");
    T.Eq("Braille", (string)added["Kind"]);
    var r2 = client.Translate("ตาก ตากลม", new ThaiBraille.Client.BrailleProfileOptions { Indent = 0 });
    T.Eq("⠞⠡⠛", r2.Pages[0].Lines[0].Cells.Substring(0, 3));
    T.Eq(1, r2.AppliedRuleIds.Count);
    T.Eq('⠛', client.Chord("FDJK")[0]);
    // Organisation corrections apply immediately (no approval step).
    var org = client.AddTextCorrection("กวาง", "กวาง", "Organization");
    T.Eq("Active", (string)org["Status"]);
    var r3 = client.Translate("ถูกวาง", new ThaiBraille.Client.BrailleProfileOptions { Indent = 0 });
    T.Eq(1, r3.AppliedRuleIds.Count);

    try { client.Call("nope"); T.True(false, "expected error"); }
    catch (ThaiBraille.Client.BrailleCoreException e) { T.Eq(-32601, e.Code); }
    try { client.Translate("x", new ThaiBraille.Client.BrailleProfileOptions { Table = "evil.ctb" }); T.True(false, "expected error"); }
    catch (ThaiBraille.Client.BrailleCoreException e) { T.Eq(-32602, e.Code); }

    client.Call("shutdown");
    client.Dispose();
    // wake the accept loop so it notices the shutdown
    try { using var poke = new System.IO.Pipes.NamedPipeClientStream(".", pipe); poke.Connect(300); } catch (TimeoutException) { }
    T.True(server.Wait(5000), "service stopped");
});
t.Test("MiniJson round trip (client JSON, no dependencies)", () =>
{
    var json = ThaiBraille.Client.MiniJson.Write(new Dictionary<string, object?> { ["a"] = "ไทย\"\n⠛", ["b"] = new List<object?> { 1L, 2.5, true, null } });
    var back = (Dictionary<string, object>)ThaiBraille.Client.MiniJson.Parse(json);
    T.Eq("ไทย\"\n⠛", (string)back["a"]);
    var list = (List<object>)back["b"];
    T.Eq(1L, (long)list[0]); T.Eq(2.5, (double)list[1]); T.Eq(true, (bool)list[2]); T.True(list[3] is null, "null");
});

// ---------- corpus ----------
t.Test("Thai corpus: no failures (known issues allowed, unverified golden must not change)", () =>
{
    var res = CorpusRunner.Run(Path.Combine(DataPaths.Root, "corpus", "thai-core.json"));
    T.Eq(0, res.Failures, res.Report);
    T.Eq(0, res.UnverifiedChanged, res.Report);
});

// ---------- Word add-in logic (pure, no Office) ----------
t.Test("Word add-in: Range.Text maps 1:1 to translator text", () =>
{
    var raw = "หัวเรื่อง\rย่อหน้า\vบรรทัด\tแท็บ\a\u0013field\u0015\u001F";
    var n = ThaiBraille.WordAddin.Logic.WordText.Normalize(raw);
    T.Eq(raw.Length, n.Length);
    T.Eq("หัวเรื่อง\nย่อหน้า\nบรรทัด แท็บ\n field \u200B", n);
});
t.Test("Word add-in: dots entry, chords and validation", () =>
{
    T.Eq("1245-136-0", ThaiBraille.WordAddin.Logic.WordText.NormalizeDots(" 1245 136,0 "));
    T.Eq(BrailleCells.FromDots("1245-136-0"), ThaiBraille.WordAddin.Logic.WordText.DotsToCells("1245 136 0"));
    T.Eq("1 2 4 5", ThaiBraille.WordAddin.Logic.WordText.CellDots('⠛'));
    T.Throws(() => ThaiBraille.WordAddin.Logic.WordText.NormalizeDots("19"));
    T.Throws(() => ThaiBraille.WordAddin.Logic.WordText.NormalizeDots("11"));
    T.Throws(() => ThaiBraille.WordAddin.Logic.WordText.ValidateWord("สอง คำ"));
    var keys = "FDSJKLA";
    var dots = string.Concat(keys.Select(k => ThaiBraille.WordAddin.Logic.WordText.ChordDot(k)));
    T.Eq("1234567", dots);
    T.Eq(8, ThaiBraille.WordAddin.Logic.WordText.ChordDot(0xBA));
});
t.Test("Word add-in: settings default to grade 1 and survive a round trip", () =>
{
    var d = new ThaiBraille.WordAddin.Logic.AddinSettings();
    T.Eq("th-g1.utb", d.Table);
    var s = ThaiBraille.WordAddin.Logic.AddinSettings.FromDictionary(new ThaiBraille.WordAddin.Logic.AddinSettings
        { Table = "th-g2.ctb", Paper = "braille-11x11.5", Width = 34, Embosser = "Index Everest-D V5", Copies = 2, Interline = false }.ToDictionary());
    T.Eq("th-g2.ctb", s.Table); T.Eq(34, s.Width); T.Eq("Index Everest-D V5", s.Embosser); T.Eq(2, s.Copies); T.True(!s.Interline, "interline");
    var bad = ThaiBraille.WordAddin.Logic.AddinSettings.FromDictionary(new Dictionary<string, string> { ["Table"] = "../evil.ctb", ["Width"] = "999", ["Copies"] = "0" });
    T.Eq("th-g1.utb", bad.Table); T.Eq(0, bad.Width); T.Eq(1, bad.Copies);
    T.Eq(34, s.ToProfile().Width);
    T.Eq(29, d.ToProfile().Width); T.Eq(27, d.ToProfile().Lines);   // A4: 32 × 28 on the page, margins 1/0/2/1
    T.Eq(32, d.EffectiveCells); T.Eq(28, d.EffectiveLines);
    T.Eq("TopLeft", d.PageNumbers); T.Eq("TopCorner", d.PrintPages);
});
t.Test("Word add-in: ink print RTF with interline text, one page per braille page", () =>
{
    var pages = new List<IList<ThaiBraille.WordAddin.Logic.InkLine>>
    {
        new List<ThaiBraille.WordAddin.Logic.InkLine> { new() { Cells = "⠛⠥", Text = "ภาษา {ไทย}" } },
        new List<ThaiBraille.WordAddin.Logic.InkLine> { new() { Cells = "⠁", Text = "x", IsPageNumber = true } },
    };
    var rtf = ThaiBraille.WordAddin.Logic.InkRtf.Build(pages, 210, 297, interline: true);
    T.True(rtf.StartsWith("{\\rtf1") && rtf.EndsWith("}"), "rtf envelope");
    T.True(rtf.Contains("\\u10267?\\u10277?"), "braille as \\u escapes");
    T.True(rtf.Contains("\\{"), "braces escaped");
    T.Eq(1, System.Text.RegularExpressions.Regex.Matches(rtf, @"\\page").Count);
    T.True(!rtf.Contains("\\cf1\\fs20 x"), "no interline under page numbers");
    T.True(rtf.All(c => c < 128), "ASCII only");
    T.Eq("ภาษา ไทย", ThaiBraille.WordAddin.Logic.WordText.LineSource("ภาษา\nไทย ครับ", new[] { (0, 4), (5, 3) }));
});

t.Test("Index embossers: every model has papers within its limits, layout command per generation", () =>
{
    foreach (var m in ThaiBraille.WordAddin.Logic.Embossers.All)
    {
        T.True(m.Papers.Length > 0, m.Id);
        foreach (var p in m.Papers) T.True(p.Cells <= m.MaxCells && p.Lines <= m.MaxLines, m.Id + " " + p.Id);
    }
    T.True(ThaiBraille.WordAddin.Logic.Embossers.All.Count(m => m.Id.StartsWith("index-")) >= 17, "all Index generations");
    var v5 = ThaiBraille.WordAddin.Logic.Embossers.Find("index-everest-d-v5");
    T.Eq("\u001bDBT0,TD0,LS50,DP2,MC3,PN0,CH30,LP27,BI0,TM0;", ThaiBraille.WordAddin.Logic.Embossers.LayoutCommand(v5, 30, 27, true, 3));
    var v3 = ThaiBraille.WordAddin.Logic.Embossers.Find("index-4x4-pro-v3");
    T.Eq("\u001bDBT0,TD0,LS50,DP1,PN0,IM1,OM0,TM0,BM0;", ThaiBraille.WordAddin.Logic.Embossers.LayoutCommand(v3, 32, 27, false, 1));
    var s3 = ThaiBraille.WordAddin.Logic.Embossers.Find("index-basic-s-v3");
    T.True(ThaiBraille.WordAddin.Logic.Embossers.LayoutCommand(s3, 32, 25, true, 1).Contains("DP1"), "Basic-S has no duplex");
    T.Eq("", ThaiBraille.WordAddin.Logic.Embossers.LayoutCommand(ThaiBraille.WordAddin.Logic.Embossers.Find("index-basic-d-v2"), 40, 25, true, 1));
    var brf = "ABC\r\n\fDEF\r\n";
    var job = ThaiBraille.WordAddin.Logic.Embossers.Job(v5, brf, 30, 27, false, 2);
    T.Eq(1, job.Sends); T.Eq(0x1b, (int)job.Data[0]); T.Eq(0x1a, (int)job.Data[^1]);
    var old = ThaiBraille.WordAddin.Logic.Embossers.Job(ThaiBraille.WordAddin.Logic.Embossers.Find("index-basic-d-v2"), brf, 40, 25, false, 2);
    T.Eq(2, old.Sends); T.Eq(brf, Encoding.ASCII.GetString(old.Data));
    T.Throws(() => ThaiBraille.WordAddin.Logic.Embossers.Job(v3, brf, 43, 25, false, 1));
    T.Throws(() => ThaiBraille.WordAddin.Logic.Embossers.Job(v5, "0123456789", 5, 25, false, 1));
    var st = new ThaiBraille.WordAddin.Logic.AddinSettings { EmbosserId = "index-basic-d-v5", EmbosserPaper = "8.5x11" };
    st.UsePaperMargins();
    // Index 8.5 × 11 in: 32 × 25 on the page; balanced half-inch margins leave 30 × 25 of text
    T.Eq(30, st.ToProfile().Width); T.Eq(25, st.ToProfile().Lines); T.Eq(32, st.EffectiveCells);
    var back = ThaiBraille.WordAddin.Logic.AddinSettings.FromDictionary(st.ToDictionary());
    T.Eq("index-basic-d-v5", back.EmbosserId); T.Eq("8.5x11", back.EmbosserPaper);
    T.Eq("generic", ThaiBraille.WordAddin.Logic.AddinSettings.FromDictionary(new Dictionary<string, string> { ["EmbosserModel"] = "nope" }).EmbosserId);
});
t.Test("paper types: same table in the translator and the add-in, every type fits, A3 and booklets present", () =>
{
    var file = ThaiBraille.WordAddin.Logic.Embossers.FilePapers;
    T.Eq(BrailleProfile.Papers.Count, file.Length);
    foreach (var f in file)
    {
        var c = BrailleProfile.Papers[f.Id];
        T.True(c.Cells == f.Cells && c.Lines == f.Lines && c.Top == f.Top && c.Bottom == f.Bottom && c.Left == f.Left && c.Right == f.Right
               && c.Booklet == f.Booklet && Math.Abs(c.W - f.WidthMm) < 0.5 && Math.Abs(c.H - f.HeightMm) < 0.5, "same values: " + f.Id);
        T.True(f.Cells * 6.2 <= f.WidthMm && f.Lines * 10.0 <= f.HeightMm, "fits the page: " + f.Id);
        T.True(f.TextCells >= 18 && f.TextLines >= 18, "useful text area: " + f.Id);
        T.True(f.ToString().Contains(f.Booklet ? "บุ๊กเล็ต" : f.Landscape ? "แนวนอน" : "แนวตั้ง"), "orientation named: " + f);
    }
    foreach (var id in new[] { "a3", "a3-landscape", "a4-booklet", "a3-booklet", "letter-booklet", "braille-booklet", "tabloid-booklet" })
        T.True(BrailleProfile.Papers.ContainsKey(id), id);
    var st = new ThaiBraille.WordAddin.Logic.AddinSettings { Paper = "a3-booklet" }; st.UsePaperMargins();
    T.Eq(29, st.TextCells); T.Eq(27, st.TextLines); T.True(st.Booklet, "booklet");
    T.True(!BrailleProfile.Papers.ContainsKey("tractor-booklet"), "no booklet for tractor feed paper");
    foreach (var m in ThaiBraille.WordAddin.Logic.Embossers.All)
        foreach (var ip in m.Papers)
        {
            T.True(ip.Left >= ip.Right && ip.Left - ip.Right <= (ip.Booklet ? 3 : 1) && ip.Top >= ip.Bottom && ip.Top - ip.Bottom <= 1, "balanced margins: " + m.Id + " " + ip.Id);
            T.True(ip.TextCells * 6.2 <= ip.WidthMm - 20 || ip.Left + ip.Right == 0, "half-inch sides: " + m.Id + " " + ip.Id);
        }
    var everest = ThaiBraille.WordAddin.Logic.Embossers.Find("index-everest-d-v5");
    var cmd = ThaiBraille.WordAddin.Logic.Embossers.LayoutCommand(everest, 28, 27, true, 1, booklet: true);
    T.True(!cmd.Contains(",DP") && cmd.Contains("BI1"), "booklet: print type from the panel, binding margin 1: " + cmd);
    T.True(ThaiBraille.WordAddin.Logic.KeyShortcut.TryParse("Ctrl+Alt+Shift+P", out var mods, out var key) && key == 'P', "shortcut");
    T.Eq("Ctrl+Alt+Shift+P", ThaiBraille.WordAddin.Logic.KeyShortcut.Format(mods, key));
    T.True(!ThaiBraille.WordAddin.Logic.KeyShortcut.TryParse("Shift+P", out _, out _), "needs Ctrl or Alt");
    T.True(ThaiBraille.WordAddin.Logic.KeyShortcut.TryParse("F9", out _, out _), "function key alone");
    T.Eq("13", ThaiBraille.WordAddin.Logic.KeyShortcut.NextPrintPage("ก [[หน้า 11]] ข [[หน้า ๑๒]] ค", 100));
    T.Eq("1", ThaiBraille.WordAddin.Logic.KeyShortcut.NextPrintPage("ไม่มี", 5));

    // the service applies a paper's margins unless told otherwise
    var e = new BrailleEngine(new BrailleProfile { CellsPerLine = 32, LinesPerPage = 28, MarginTop = 1, MarginLeft = 1, MarginRight = 1 }, seg);
    var r = e.Translate(string.Join(" ", Enumerable.Repeat("นักเรียนอ่านหนังสือ", 40)));
    T.True(r.Document.AllLines.All(l => l.Length <= 31), "right margin kept");
});

t.Test("plain text files: UTF-8, UTF-16, Thai ANSI (874), offsets kept", () =>
{
    var dir = Path.Combine(Path.GetTempPath(), "tbs-pt-" + Guid.NewGuid().ToString("N")[..6]);
    Directory.CreateDirectory(dir);
    var text = "ภาษาไทย\r\nบรรทัดสอง";
    File.WriteAllText(Path.Combine(dir, "u8.txt"), text, new UTF8Encoding(false));
    File.WriteAllText(Path.Combine(dir, "u8bom.txt"), text, new UTF8Encoding(true));
    File.WriteAllText(Path.Combine(dir, "u16.txt"), text, Encoding.Unicode);
    var ansi = text.Select(c => c < 0x80 ? (byte)c : (byte)(c - 0x0E01 + 0xA1)).ToArray();
    File.WriteAllBytes(Path.Combine(dir, "ansi.txt"), ansi);
    foreach (var f in new[] { "u8.txt", "u8bom.txt", "u16.txt", "ansi.txt" })
        T.Eq(text, ThaiBraille.WordAddin.Logic.PlainText.Read(Path.Combine(dir, f)), f);
    var tt = ThaiBraille.WordAddin.Logic.PlainText.ToTranslatorText(text);
    T.Eq(text.Length, tt.Length); T.True(!tt.Contains('\r'), "no CR");
    T.Eq(Tuple.Create(2, 2), ThaiBraille.WordAddin.Logic.PlainText.LineColumn(tt, text.IndexOf("รร")));
    Directory.Delete(dir, true);
});

ImportTests.Run(t);
RepairTests.Run(t, seg);
BackTests.Run(t, seg);
LanguageTests.Run(t, seg);
GraphicTests.Run(t, seg);
MixedBackTests.Run(t, seg);
BookTests.Run(t, seg);
TableNoteTests.Run(t, seg);
TeamBatchTests.Run(t);
AsSeenTests.Run(t, seg);
PictureTests.Run(t, seg);

return t.Summary();

static class BrailleTranslatorProbe
{
    // CleanCut is internal; reach it through reflection to keep the public API small.
    private static readonly System.Reflection.MethodInfo M = typeof(BrailleTranslator)
        .GetMethod("CleanCut", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    public static int Cut(int[] sources, int boundary) => (int)M.Invoke(null, new object[] { sources, boundary })!;
}

sealed class T
{
    private int _pass, _fail;
    public void Test(string name, Action body)
    {
        try { body(); _pass++; Console.WriteLine($"  ✓ {name}"); }
        catch (Exception ex) { _fail++; Console.WriteLine($"  ✗ {name}\n      {ex.GetBaseException().Message.Replace("\n", "\n      ")}"); }
    }
    public int Summary() { Console.WriteLine($"\n{_pass} passed, {_fail} failed"); return _fail; }
    public static void Eq<TV>(TV expected, TV actual, string? msg = null)
    {
        if (!EqualityComparer<TV>.Default.Equals(expected, actual))
            throw new Exception($"{msg}\n expected: {expected}\n   actual: {actual}");
    }
    public static void True(bool cond, string msg) { if (!cond) throw new Exception("expected true: " + msg); }
    public static void Throws(Action a) { try { a(); } catch { return; } throw new Exception("expected an exception"); }
}
