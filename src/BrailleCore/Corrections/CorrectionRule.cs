using System.Text.Json.Serialization;
using ThaiBraille.Core.Segmentation;

namespace ThaiBraille.Core.Corrections;

public enum RuleKind
{
    /// <summary>Word → braille cells typed with six keys (source text was right, braille was wrong).</summary>
    Braille,
    /// <summary>Word → corrected text; '|' marks word breaks (OCR error, misspelling, wrong segmentation).</summary>
    Text,
    /// <summary>Reading back: braille cells of a word (Source) → its print text (Result), e.g. ⠛⠙ → "good" rather
    /// than "กด". Chosen while checking a back-translated file; used only when reading braille back.</summary>
    Back,
}

/// <summary>Where a correction applies. Higher scopes are overridden by narrower ones.</summary>
public enum RuleScope { Organization = 0, User = 1, Document = 2, Once = 3 }

public enum RuleStatus { Active, PendingApproval, Disabled }

/// <summary>One stored correction (design doc section 13).</summary>
public sealed record CorrectionRule
{
    public long Id { get; init; }
    public RuleKind Kind { get; init; }
    /// <summary>The word as it appears after normalization (matched as a whole word only).</summary>
    public required string Source { get; init; }
    /// <summary>Braille: Unicode braille cells. Text: replacement text, '|' = word break.</summary>
    public required string Result { get; init; }
    /// <summary>Table the rule was made for, e.g. "th-g2.ctb"; "*" applies to all tables (typical for Text rules).</summary>
    public string Table { get; init; } = "*";
    public string? TableVersion { get; init; }
    public RuleScope Scope { get; init; } = RuleScope.User;
    public RuleStatus Status { get; init; } = RuleStatus.Active;
    public string? CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public string? ApprovedBy { get; init; }
    public long Uses { get; init; }
    public string? Note { get; init; }

    [JsonIgnore] public string ResultPlain => Result.Replace("|", "");

    public bool AppliesTo(string table)
    {
        if (Table == "*" || string.Equals(Table, table, StringComparison.OrdinalIgnoreCase)) return true;
        // A rule for a Thai word follows the Thai grade: made with ไทยเกรด 1 + UEB, it also applies with ไทยเกรด 1 + EBAE.
        if (!Source.Any(c => c >= '\u0E00' && c <= '\u0E7F')) return false;
        var a = Translation.TableCatalog.SplitThai(Table);
        var b = Translation.TableCatalog.SplitThai(table);
        return a is not null && b is not null && a.Value.Grade == b.Value.Grade;
    }

    /// <summary>Turns the rule into a word the segmenter must respect.</summary>
    public ForcedWord ToForcedWord()
    {
        if (Kind == RuleKind.Braille)
            return new ForcedWord(Source, Array.Empty<int>(), Id, Result);
        // Text rule whose letters are unchanged = pure segmentation fix (e.g. ถูกวาง → ถูก|วาง)
        if (ResultPlain == Source)
        {
            var inner = new List<int>(); int pos = 0;
            foreach (var c in Result) { if (c == '|') inner.Add(pos); else pos++; }
            return new ForcedWord(Source, inner.ToArray(), Id);
        }
        return new ForcedWord(Source, Array.Empty<int>(), Id) { Replacement = Result };
    }
}
