using System.Globalization;
using System.Text;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Formatting;

/// <summary>
/// Book production: volumes, cover pages, contents and transcriber's notes. The text is paginated first, then
/// split into volumes at chapters near the wanted size (or at [[เล่มใหม่]]); each volume gets its preliminary
/// pages, numbered apart (ก1, ก2…) so the text keeps its own page numbers.
/// </summary>
public sealed partial class LineFormatter
{
    private const char Guide = '⠐';     // dot 5: guide dots between a contents entry and its page number

    private void Book(BrailleDocument doc, List<BrailleLine> lines, Func<int, string>? numberCells, bool corner)
    {
        var b = _p.Book;
        var all = Paginate(lines, numberCells, corner, 1);

        // ---- where volumes start (page indexes into `all`)
        var starts = new List<int> { 0 };
        int target = b.VolumePages;
        for (int i = 1; i < all.Count; i++)
        {
            var first = FirstText(all[i]);
            if (first?.BreakBefore == BreakKind.Volume) { starts.Add(i); continue; }
            if (target <= 0) continue;
            int sinceStart = i - starts[^1];
            if (sinceStart < target) continue;
            // at the limit: go back to the nearest chapter start in the last 30% of the volume
            int earliest = starts[^1] + Math.Max(1, (int)Math.Ceiling(target * 0.7));
            int best = i;
            for (int j = i; j >= earliest; j--)
                if (StartsChapter(all[j], 1)) { best = j; break; }
            if (best == i)
                for (int j = i; j >= earliest; j--)
                    if (StartsChapter(all[j], 3)) { best = j; break; }
            if (best > starts[^1]) starts.Add(best);
        }
        int volumes = starts.Count;

        // ---- paginate each volume's text again (numbers restart or run on) and add its preliminary pages
        int nextNumber = 1;
        for (int v = 0; v < volumes; v++)
        {
            int fromLine = all[starts[v]].StartLine;
            int toLine = v + 1 < volumes ? all[starts[v + 1]].StartLine : lines.Count;
            var volLines = lines.GetRange(fromLine, toLine - fromLine);
            if (volLines.Count > 0) volLines[0].BreakBefore = BreakKind.None;
            int firstNumber = b.RestartNumbers ? 1 : nextNumber;
            var text = Paginate(volLines, numberCells, corner, firstNumber);
            nextNumber = firstNumber + text.Count;

            string? firstPrint = text.SelectMany(p => p.Lines).FirstOrDefault(l => l.PrintPage is not null)?.PrintPage;
            string? lastPrint = text.SelectMany(p => p.Lines).LastOrDefault(l => l.PrintPage is not null)?.PrintPage;
            var prelim = new List<List<BrailleLine>>();
            if (b.Cover) prelim.AddRange(Pages(Cover(v + 1, volumes, firstNumber, firstNumber + text.Count - 1, firstPrint, lastPrint)));
            if (v == 0 && !string.IsNullOrWhiteSpace(b.Note)) prelim.AddRange(TextPages("หมายเหตุผู้ถอด", b.Note!));
            if (b.Contents)
            {
                var entries = Entries(text, Math.Clamp(b.ContentsLevels, 1, 3));
                if (entries.Count > 0) prelim.AddRange(Contents(entries, volumes > 1 ? $"สารบัญ เล่ม {v + 1}" : "สารบัญ"));
            }

            int firstPage = doc.Pages.Count;
            int pn = 1;
            foreach (var body in prelim)
            {
                // the cover shows no number; the other preliminary pages ก2, ก3…
                bool cover = b.Cover && pn == 1;
                var label = b.PrelimPrefix + pn.ToString(CultureInfo.InvariantCulture);
                var page = new BraillePage { Number = pn, Prelim = true, Volume = v + 1, Label = cover ? "" : label };
                if (!cover && numberCells is not null && _p.PageNumbers != PageNumberPosition.None)
                    AddPrelimNumber(page, body, _printCells!(label));
                else page.Lines.AddRange(body);
                doc.Pages.Add(page);
                pn++;
            }
            foreach (var p in text) { p.Volume = v + 1; doc.Pages.Add(p); }
            doc.Volumes.Add(new VolumeInfo(v + 1, firstPage, doc.Pages.Count - firstPage, firstNumber, firstNumber + text.Count - 1, firstPrint, lastPrint));
        }
    }

    /// <summary>One volume, no book pages (the ordinary document).</summary>
    private static void AddVolume(BrailleDocument doc, int number, int firstPage)
    {
        var text = doc.Pages.Skip(firstPage).ToList();
        string? fp = text.SelectMany(p => p.Lines).FirstOrDefault(l => l.PrintPage is not null)?.PrintPage;
        string? lp = text.SelectMany(p => p.Lines).LastOrDefault(l => l.PrintPage is not null)?.PrintPage;
        doc.Volumes.Add(new VolumeInfo(number, firstPage, text.Count, text.FirstOrDefault()?.Number ?? 1, text.LastOrDefault()?.Number ?? 1, fp, lp));
    }

    private BrailleLine? FirstText(BraillePage p) => p.Lines.FirstOrDefault(l => !l.IsPageNumber && !l.IsHeader && !IsLineEmpty(l) && l.Paragraph >= 0);

    /// <summary>The page starts with a heading of level ≤ <paramref name="level"/>.</summary>
    private bool StartsChapter(BraillePage p, int level)
    {
        var l = FirstText(p);
        if (l is null) return false;
        var s = Style(l.Paragraph);
        return s == ParagraphStyle.Heading1 || (level >= 2 && s == ParagraphStyle.Heading2) || (level >= 3 && s == ParagraphStyle.Heading3);
    }

    // ------------------------------------------------------------------ preliminary pages

    private List<string> Text(string text, int width) =>
        _headerLines is null ? new List<string>() : _headerLines(text, Math.Max(4, width));

    private BrailleLine Fixed(string cells, int at = 0)
    {
        var l = new BrailleLine { Fixed = true };
        if (at > 0) l.Cells.Append(BrailleCells.Blank, at);
        l.Cells.Append(cells.Length + at <= _p.CellsPerLine ? cells : cells[..Math.Max(0, _p.CellsPerLine - at)]);
        return l;
    }

    private void Centred(List<BrailleLine> page, string text)
    {
        foreach (var c in Text(text, _p.CellsPerLine - 2)) page.Add(Fixed(c, Math.Max(0, (_p.CellsPerLine - c.Length) / 2)));
    }

    /// <summary>Cover: title, author, volume, page ranges, who produced it — centred, on one page (more if long).</summary>
    private List<BrailleLine> Cover(int volume, int volumes, int firstBraille, int lastBraille, string? firstPrint, string? lastPrint)
    {
        var b = _p.Book;
        var page = new List<BrailleLine>();
        page.Add(new BrailleLine { Fixed = true });
        Centred(page, string.IsNullOrWhiteSpace(b.Title) ? "หนังสืออักษรเบรลล์" : b.Title!);
        if (!string.IsNullOrWhiteSpace(b.Author)) { page.Add(new BrailleLine { Fixed = true }); Centred(page, b.Author!); }
        page.Add(new BrailleLine { Fixed = true });
        if (volumes > 1) Centred(page, $"เล่ม {volume} จาก {volumes} เล่ม");
        Centred(page, $"หน้าอักษรเบรลล์ {firstBraille} ถึง {lastBraille}");
        if (firstPrint is not null) Centred(page, firstPrint == lastPrint ? $"หน้าตาดี {firstPrint}" : $"หน้าตาดี {firstPrint} ถึง {lastPrint}");
        var made = new List<string>();
        if (!string.IsNullOrWhiteSpace(b.Producer)) made.Add("ผลิตโดย " + b.Producer);
        if (!string.IsNullOrWhiteSpace(b.Transcriber)) made.Add("ถอดอักษรเบรลล์โดย " + b.Transcriber);
        if (!string.IsNullOrWhiteSpace(b.Proofreader)) made.Add("ตรวจทานโดย " + b.Proofreader);
        if (!string.IsNullOrWhiteSpace(b.Year)) made.Add("ปีที่ผลิต " + b.Year);
        if (made.Count > 0)
        {
            page.Add(new BrailleLine { Fixed = true });
            foreach (var m in made) Centred(page, m);
        }
        return page;
    }

    /// <summary>A titled text (transcriber's notes) as pages: paragraphs from cell 3, runover from cell 1.</summary>
    private List<List<BrailleLine>> TextPages(string title, string text)
    {
        var lines = new List<BrailleLine>();
        Centred(lines, title);
        lines.Add(new BrailleLine { Fixed = true });
        foreach (var para in text.Replace("\r", "").Split('\n').Where(t => t.Trim().Length > 0))
        {
            var cells = Text(para.Trim(), _p.CellsPerLine - _p.ParagraphIndent);
            // wrap again at full width for the following lines
            var joined = string.Join(BrailleCells.Blank.ToString(), cells);
            int at = 0; bool first = true;
            while (at < joined.Length)
            {
                int room = _p.CellsPerLine - (first ? _p.ParagraphIndent : 0);
                int take = Math.Min(room, joined.Length - at);
                if (at + take < joined.Length)
                {
                    int sp = joined.LastIndexOf(BrailleCells.Blank, at + take, take);
                    if (sp > at) take = sp - at;
                }
                lines.Add(Fixed(joined.Substring(at, take).Trim(BrailleCells.Blank), first ? _p.ParagraphIndent : 0));
                at += take;
                while (at < joined.Length && joined[at] == BrailleCells.Blank) at++;
                first = false;
            }
        }
        return Pages(lines);
    }

    private sealed record Entry(int Level, string Cells, string Number);

    /// <summary>Headings of the volume with the braille page each starts on.</summary>
    private List<Entry> Entries(List<BraillePage> pages, int levels)
    {
        var list = new List<Entry>();
        var seen = new HashSet<int>();
        foreach (var p in pages)
            foreach (var l in p.Lines)
            {
                if (l.Paragraph < 0 || IsLineEmpty(l) || l.IsHeader || l.IsPageNumber) continue;
                var s = Style(l.Paragraph);
                int level = s == ParagraphStyle.Heading1 ? 1 : s == ParagraphStyle.Heading2 ? 2 : s == ParagraphStyle.Heading3 ? 3 : 0;
                if (level == 0 || level > levels || !seen.Add(l.Paragraph)) continue;
                // all lines of the heading (it may wrap onto the next lines, even the next page)
                var cells = string.Join(BrailleCells.Blank.ToString(), pages.SelectMany(x => x.Lines)
                    .Where(x => x.Paragraph == l.Paragraph && !IsLineEmpty(x) && !x.IsHeader && !x.IsPageNumber)
                    .Select(x => x.ToString().Trim(BrailleCells.Blank)));
                list.Add(new Entry(level, cells, p.Label));
            }
        return list;
    }

    /// <summary>Contents pages: entry, guide dots, braille page number at the right; levels indented by 2 cells.</summary>
    private List<List<BrailleLine>> Contents(List<Entry> entries, string title)
    {
        int W = _p.CellsPerLine;
        var lines = new List<BrailleLine>();
        Centred(lines, title);
        lines.Add(new BrailleLine { Fixed = true });
        foreach (var e in entries)
        {
            var number = int.TryParse(e.Number, out var nn) && _numberCells is not null ? _numberCells(nn) : _printCells!(e.Number);
            int indent = 2 * (e.Level - 1), runover = indent + 2;
            int width = W - number.Length - 3;     // room for the entry on the line with the number
            var words = e.Cells.Split(BrailleCells.Blank, StringSplitOptions.RemoveEmptyEntries);
            var cur = new StringBuilder();
            int at = indent;
            foreach (var w in words)
            {
                if (cur.Length > 0 && at + cur.Length + 1 + w.Length > W)
                {
                    lines.Add(Fixed(cur.ToString(), at));
                    cur.Clear(); at = runover;
                }
                if (cur.Length > 0) cur.Append(BrailleCells.Blank);
                cur.Append(w.Length > W - at ? w[..(W - at)] : w);
            }
            // last line of the entry: text, guide dots, number at the right
            var last = cur.ToString();
            if (at + last.Length > width) { lines.Add(Fixed(last, at)); last = ""; at = runover; }
            var row = new StringBuilder(new string(BrailleCells.Blank, W));
            for (int i = 0; i < last.Length; i++) row[at + i] = last[i];
            int dotsFrom = at + last.Length + 1, dotsTo = W - number.Length - 2;
            for (int i = dotsFrom; i <= dotsTo; i++) row[i] = Guide;
            for (int i = 0; i < number.Length; i++) row[W - number.Length + i] = number[i];
            lines.Add(Fixed(row.ToString().TrimEnd(BrailleCells.Blank)));
        }
        return Pages(lines);
    }

    /// <summary>Lines → preliminary pages (one line kept free for the page number).</summary>
    private List<List<BrailleLine>> Pages(List<BrailleLine> lines)
    {
        int per = Math.Max(1, _p.LinesPerPage - (_p.PageNumbers != PageNumberPosition.None ? 1 : 0));
        var pages = new List<List<BrailleLine>>();
        for (int i = 0; i < lines.Count; i += per) pages.Add(lines.Skip(i).Take(per).ToList());
        if (pages.Count == 0) pages.Add(new List<BrailleLine>());
        return pages;
    }

    /// <summary>A preliminary page number on its own top line (left or right as the text pages), or at the bottom.</summary>
    private void AddPrelimNumber(BraillePage page, List<BrailleLine> body, string number)
    {
        int W = _p.CellsPerLine;
        var num = new BrailleLine { Fixed = true, IsPageNumber = true };
        if (_p.PageNumbers == PageNumberPosition.TopLeft) num.Cells.Append(number);
        else num.Cells.Append(BrailleCells.Blank, Math.Max(0, W - number.Length)).Append(number.Length <= W ? number : number[..W]);
        if (_p.PageNumbers == PageNumberPosition.BottomRight)
        {
            page.Lines.AddRange(body);
            while (page.Lines.Count < _p.LinesPerPage - 1) page.Lines.Add(new BrailleLine { Fixed = true });
            page.Lines.Add(num);
        }
        else
        {
            page.Lines.Add(num);
            page.Lines.AddRange(body);
        }
    }
}
