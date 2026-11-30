using System.Text.RegularExpressions;

namespace ThaiBraille.Core.Formatting;

/// <summary>Something to look at before printing, at a place in the source text (−1 = the whole document).</summary>
public sealed record ProofIssue(string Kind, string Message, int Start, int Length, string Page);

/// <summary>
/// The check before printing (ตรวจก่อนพิมพ์): words cut in the middle, characters the table cannot translate,
/// print page numbers out of order, pictures larger than a page, very short or very long volumes, a book without
/// headings for its contents. Unknown words and layout guesses are reported separately (review items).
/// </summary>
public static class Proofing
{
    // liblouis writes an undefined character as '\xHHHH' in braille: ⠄ ⡳ ⠭ …
    private static readonly Regex Undefined = new("⠄?⡳⠭", RegexOptions.Compiled);

    public static List<ProofIssue> Check(TranslationResult r, BrailleProfile p)
    {
        var issues = new List<ProofIssue>();
        var doc = r.Document;
        string PageOf(BrailleLine l) => doc.Pages.FirstOrDefault(pg => pg.Lines.Contains(l))?.Label ?? "";
        (int Start, int Length) Source(BrailleLine l)
        {
            if (l.Spans.Count == 0) return (-1, 0);
            int a = l.Spans.Min(s => s.SourceStart), b = l.Spans.Max(s => s.SourceStart + s.SourceLength);
            int oa = r.OriginalIndex(a), ob = r.OriginalIndex(Math.Max(a, b - 1));
            return oa < 0 ? (-1, 0) : (oa, Math.Max(1, ob - oa + 1));
        }

        // words cut where they have no syllable break
        foreach (var l in doc.AllLines.Where(l => l.HardSplit))
        {
            var (s, n) = Source(l);
            issues.Add(new ProofIssue("HardSplit", "คำถูกตัดกลางคำ (ไม่ตรงพยางค์)", s, n, PageOf(l)));
        }

        // characters the table cannot translate
        foreach (var t in r.Tokens)
            if (Undefined.IsMatch(t.Cells))
            {
                int s = r.OriginalIndex(t.Source.Start);
                issues.Add(new ProofIssue("Undefined", $"ตารางแปลอักขระ \"{t.Source.Text.Trim()}\" ไม่ได้ (ออกเป็นรหัส)", s, t.Source.Length,
                    PageOf(doc.AllLines.FirstOrDefault(l => l.Spans.Any(sp => sp.SourceStart == t.Source.Start)) ?? new BrailleLine())));
            }

        // print page numbers: repeated, or going backwards
        string? lastLabel = null; int? lastNumber = null;
        var seen = new HashSet<string>();
        foreach (var l in doc.AllLines)
        {
            if (l.PrintPage is null || l.PrintPage == lastLabel) continue;
            var label = l.PrintPage;
            var (s, n) = Source(l);
            if (!seen.Add(label)) issues.Add(new ProofIssue("PrintPage", $"หน้าตาดี {label} ซ้ำ", s, n, PageOf(l)));
            else if (int.TryParse(label, out var num) && lastNumber is int ln && num < ln)
                issues.Add(new ProofIssue("PrintPage", $"หน้าตาดี {label} มาหลังหน้า {ln}", s, n, PageOf(l)));
            if (int.TryParse(label, out var nn)) lastNumber = nn;
            lastLabel = label;
        }

        // pictures that do not fit on one page
        foreach (var g in doc.AllLines.Where(l => l.IsGraphic && !l.IsTable).GroupBy(l => l.GraphicGroup))
        {
            var pages = g.Select(PageOf).Distinct().ToList();
            if (pages.Count > 1)
                issues.Add(new ProofIssue("Graphic", $"ภาพนูนยาวเกินหนึ่งหน้า (หน้า {pages[0]}–{pages[^1]}) ลดขนาดภาพหรือแบ่งภาพ", -1, 0, pages[0]));
        }

        // volumes
        if (doc.Volumes.Count > 1 && p.Book.VolumePages > 0)
            foreach (var v in doc.Volumes)
            {
                int text = doc.Pages.Skip(v.FirstPage).Take(v.PageCount).Count(pg => !pg.Prelim);
                if (text > p.Book.VolumePages * 1.1)
                    issues.Add(new ProofIssue("Volume", $"เล่ม {v.Number} ยาว {text} หน้า เกินที่ตั้งไว้ {p.Book.VolumePages} หน้า", -1, 0, ""));
                else if (v.Number < doc.Volumes.Count && text < p.Book.VolumePages * 0.5)
                    issues.Add(new ProofIssue("Volume", $"เล่ม {v.Number} สั้นเพียง {text} หน้า (ตัดที่ [[เล่มใหม่]] หรือที่บท)", -1, 0, ""));
            }
        if (p.Book.Contents && !r.Styles.Any(s => s is ParagraphStyle.Heading1 or ParagraphStyle.Heading2 or ParagraphStyle.Heading3))
            issues.Add(new ProofIssue("Contents", "ตั้งให้มีสารบัญ แต่เอกสารไม่มีหัวเรื่อง (ใช้สไตล์หัวเรื่องใน Word หรือ # นำหน้า)", -1, 0, ""));

        // lines wider than the paper (should never happen: a sign of a broken setting)
        foreach (var l in doc.AllLines.Where(l => l.Length > doc.CellsPerLine))
            issues.Add(new ProofIssue("Width", $"บรรทัดยาว {l.Length} ช่อง เกิน {doc.CellsPerLine} ช่อง", Source(l).Start, Source(l).Length, PageOf(l)));
        return issues;
    }
}
