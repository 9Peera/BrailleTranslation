using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;

namespace ThaiBraille.Core;

/// <summary>
/// Thai test corpus (design doc gate G1). Segmentation and normalization cases are checked exactly.
/// Braille cases carry "verified": only cases a braille expert has signed off are hard failures;
/// unverified cases are golden regression values taken from the current liblouis tables.
/// </summary>
public sealed class Corpus
{
    public string Name { get; set; } = "";
    public List<SegCase> Segmentation { get; set; } = new();
    public List<NormCase> Normalize { get; set; } = new();
    public List<BrailleCase> Braille { get; set; } = new();

    public sealed class SegCase { public string Text { get; set; } = ""; public string Expected { get; set; } = ""; public string? Note { get; set; } public bool Known { get; set; } }
    public sealed class NormCase { public string Input { get; set; } = ""; public string Expected { get; set; } = ""; public string? Note { get; set; } }
    public sealed class BrailleCase
    {
        public string Table { get; set; } = "th-g1.utb";
        public string Text { get; set; } = "";
        public string Cells { get; set; } = "";
        public bool Verified { get; set; }
        public string? VerifiedBy { get; set; }
        public string? Note { get; set; }
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

public sealed record CorpusResult(int Passed, int Failures, int UnverifiedChanged, string Report);

public static class CorpusRunner
{
    /// <summary>Segmentation as "word|word word" (Thai word joins as '|', spaces kept).</summary>
    public static string Joined(IReadOnlyList<Segment> segs)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < segs.Count; i++)
        {
            if (i > 0 && segs[i].IsThaiWord && segs[i - 1].IsThaiWord) sb.Append('|');
            sb.Append(segs[i].Kind == SegmentKind.Newline ? "\n" : segs[i].Text);
        }
        return sb.ToString();
    }

    /// <summary>Braille for a text on one unbounded line (no layout effects).</summary>
    public static string Cells(BrailleEngine engine, string text) =>
        string.Concat(engine.Translate(text).Tokens.Select(t => t.Cells));

    public static CorpusResult Run(string path, string? onlyTable = null)
    {
        var corpus = JsonSerializer.Deserialize<Corpus>(File.ReadAllText(path), Corpus.Json) ?? new Corpus();
        var sb = new StringBuilder();
        int pass = 0, fail = 0, unverifiedChanged = 0, known = 0;
        var segmenter = ThaiSegmenter.LoadDefault();

        foreach (var c in corpus.Normalize)
        {
            var got = ThaiNormalizer.Normalize(c.Input).Text;
            if (got == c.Expected) pass++; else { fail++; sb.AppendLine($"FAIL normalize: {Esc(c.Input)} → {Esc(got)} (expected {Esc(c.Expected)}) {c.Note}"); }
        }

        var engines = new Dictionary<string, BrailleEngine>();
        BrailleEngine E(string table) => engines.TryGetValue(table, out var e) ? e
            : engines[table] = new BrailleEngine(new BrailleProfile { Table = table, CellsPerLine = 10_000, ParagraphIndent = 0 }, segmenter);

        foreach (var c in corpus.Segmentation)
        {
            var got = Joined(E("th-g1.utb").Translate(c.Text).Segments);
            if (got == c.Expected) { pass++; if (c.Known) sb.AppendLine($"FIXED known issue: {c.Text} → {got} (set known=false)"); }
            else if (c.Known) { known++; sb.AppendLine($"KNOWN segment: {c.Text} → {got} (expected {c.Expected}) {c.Note}"); }
            else { fail++; sb.AppendLine($"FAIL segment: {c.Text} → {got} (expected {c.Expected}) {c.Note}"); }
        }

        foreach (var c in corpus.Braille.Where(b => onlyTable is null || b.Table == onlyTable))
        {
            var got = Cells(E(c.Table), c.Text);
            if (got == c.Cells) pass++;
            else if (c.Verified) { fail++; sb.AppendLine($"FAIL braille [{c.Table}] (verified by {c.VerifiedBy}): {c.Text} → {got} (expected {c.Cells})"); }
            else { unverifiedChanged++; sb.AppendLine($"CHANGED braille [{c.Table}] (unverified golden): {c.Text} → {got} (was {c.Cells})"); }
        }

        int verified = corpus.Braille.Count(b => b.Verified);
        sb.AppendLine($"== {corpus.Name}: ผ่าน {pass}, ไม่ผ่าน {fail}, ปัญหาที่ทราบแล้ว {known}, golden ที่ยังไม่ตรวจและเปลี่ยนไป {unverifiedChanged} | กรณีเบรลล์ที่ผู้เชี่ยวชาญรับรองแล้ว {verified}/{corpus.Braille.Count}");
        return new CorpusResult(pass, fail, unverifiedChanged, sb.ToString());
    }

    private static string Esc(string s) => string.Concat(s.Select(ch => ch < 0x20 || (ch >= 0xF700 && ch <= 0xF8FF) || ch is '​' ? $"\\u{(int)ch:X4}" : ch.ToString()));
}
