using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Text;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core;

public sealed record TranslationResult(
    NormalizedText Normalized,
    IReadOnlyList<Segment> Segments,
    IReadOnlyList<BrailleToken> Tokens,
    BrailleDocument Document,
    IReadOnlyList<long> AppliedRuleIds)
{
    /// <summary>Segments that need a human look (disputed segmentation, unknown words).</summary>
    public IEnumerable<Segment> ReviewItems => Segments.Where(s => s.Flags != ReviewFlag.None);

    /// <summary>Maps a normalized-text index back to the original input index.</summary>
    public int OriginalIndex(int normalizedIndex) =>
        normalizedIndex >= 0 && normalizedIndex < Normalized.SourceIndex.Length ? Normalized.SourceIndex[normalizedIndex] : -1;
}

/// <summary>
/// The BrailleCore pipeline (design doc 4–5 and 13): normalize → segment (forced words from corrections,
/// ICU, dictionary second opinion, syllables) → liblouis → line/page layout.
/// </summary>
public sealed class BrailleEngine
{
    private readonly ThaiSegmenter _segmenter;
    public BrailleProfile Profile { get; }

    public BrailleEngine(BrailleProfile profile, ThaiSegmenter segmenter)
    {
        Profile = profile;
        _segmenter = segmenter;
    }

    public static BrailleEngine CreateDefault(BrailleProfile? profile = null) =>
        new(profile ?? new BrailleProfile(), ThaiSegmenter.LoadDefault());

    public ThaiSegmenter Segmenter => _segmenter;

    /// <summary>liblouis table list: the Thai table by absolute path (its includes resolve from the same folder).</summary>
    public string TableList => ResolveTable(Profile.Table);

    public static string ResolveTable(string table) =>
        Path.IsPathRooted(table) ? table : DataPaths.Table(table);

    public TranslationResult Translate(string text, RuleSet? rules = null)
    {
        var norm = ThaiNormalizer.Normalize(text);
        var forced = rules?.ForcedWords() ?? Array.Empty<ForcedWord>();
        var segments = _segmenter.Segment(norm.Text, norm.HintBreaks, forced);
        var tokens = new BrailleTranslator(TableList).Translate(segments, Profile.SpaceBetweenThaiWords);
        var doc = new LineFormatter(Profile).Format(tokens);
        var applied = segments.Where(s => s.RuleId is not null).Select(s => s.RuleId!.Value).ToList();
        return new TranslationResult(norm, segments, tokens, doc, applied);
    }

    /// <summary>Plain liblouis output for a single word (used to check whether a correction is still needed).</summary>
    public string TranslateWordRaw(string word) => Louis.Translate(TableList, word).Cells;
}
