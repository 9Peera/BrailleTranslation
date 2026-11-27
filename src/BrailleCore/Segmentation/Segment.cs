namespace ThaiBraille.Core.Segmentation;

public enum SegmentKind { ThaiWord, Space, Newline, Number, Other }

/// <summary>Why a segment was flagged for human review.</summary>
[Flags]
public enum ReviewFlag { None = 0, SegmentationDisputed = 1, UnknownWord = 2, LowOcrConfidence = 4 }

/// <summary>A unit of text produced by segmentation. Offsets refer to the normalized text.</summary>
public sealed record Segment(int Start, int Length, string Text, SegmentKind Kind)
{
    public int End => Start + Length;
    public ReviewFlag Flags { get; init; }
    /// <summary>Correction rule that fixed this segment, if any.</summary>
    public long? RuleId { get; init; }
    /// <summary>Braille cells to use instead of liblouis (from a braille correction rule).</summary>
    public string? BrailleOverride { get; init; }
    /// <summary>Corrected text to translate instead of <see cref="Text"/> ('|' = word break).</summary>
    public string? Replacement { get; init; }
    /// <summary>Offsets (relative to Start) where a too-long word may be split across lines (syllables).</summary>
    public int[] InnerBreaks { get; init; } = Array.Empty<int>();
    public bool IsThaiWord => Kind == SegmentKind.ThaiWord;
}

/// <summary>
/// A word the segmenter must keep, coming from a correction rule or the organisation dictionary.
/// InnerBoundaries (relative offsets) split it into several words, e.g. ถูก|วาง.
/// </summary>
public sealed record ForcedWord(string Text, int[] InnerBoundaries, long? RuleId = null, string? BrailleOverride = null)
{
    /// <summary>Corrected text to translate instead of <see cref="Text"/> ('|' = word break).</summary>
    public string? Replacement { get; init; }
}
