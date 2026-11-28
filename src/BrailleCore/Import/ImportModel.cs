namespace ThaiBraille.Core.Import;

/// <summary>
/// An imported document as translator input: one line per paragraph, headings as Markdown ("# ", "## " …) so the
/// formatter centres them (profile.markdown = true).
/// </summary>
public sealed class ImportedDocument
{
    public string Title { get; set; } = "";
    public string Format { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Warnings { get; } = new();
    /// <summary>Pages (1-based) whose text came from OCR, and pages that had no text and could not be read.</summary>
    public List<int> OcrPages { get; } = new();
    public List<int> UnreadPages { get; } = new();
    public int PageCount { get; set; }
    /// <summary>Thai repairs made to OCR/PDF text: spaces removed, marks moved, floating marks dropped.</summary>
    public int SpacesRemoved, MarksMoved, MarksDropped;
}

public sealed class ImportOptions
{
    /// <summary>OCR for images and PDF pages without a text layer; null = none (such pages are reported).</summary>
    public Ocr.IOcrEngine? Ocr { get; set; }
    /// <summary>Run OCR on every PDF page, even pages with text (for PDFs whose text layer is garbled).</summary>
    public bool ForceOcr { get; set; }
    public Action<string>? Progress { get; set; }
    /// <summary>Repair Thai spacing and floating marks in OCR and PDF text (default on).</summary>
    public bool RepairThai { get; set; } = true;
    public CancellationToken Cancel { get; set; }
}

/// <summary>
/// Builds the paragraph text: collapses whitespace, one line per paragraph, Markdown headings. When a document
/// has no heading markup, font sizes noted per paragraph (from CSS) turn large short paragraphs into headings.
/// </summary>
public sealed class TextBuilder
{
    private readonly List<(string Text, int Heading, double Size)> _paras = new();
    private readonly System.Text.StringBuilder _para = new();
    private int _heading;
    private double _size;
    private bool _pendingSpace;

    public void Text(string s)
    {
        foreach (var ch in s)
        {
            if (ch == '\u00A0' || char.IsWhiteSpace(ch) && ch != '\u200B') { _pendingSpace = _para.Length > 0; continue; }
            if (_pendingSpace) { _para.Append(' '); _pendingSpace = false; }
            _para.Append(ch);
        }
    }

    /// <summary>Font size (pt) of text in the current paragraph, for heading detection.</summary>
    public void NoteSize(double pt) { if (pt > _size) _size = pt; }

    /// <summary>Ends the paragraph; the next one is a heading of this level (1–6) or body (0).</summary>
    public void Break(int nextHeading = 0)
    {
        Flush();
        _heading = nextHeading;
    }

    public void Heading(int level) { Break(Math.Clamp(level, 1, 6)); }

    private void Flush()
    {
        var p = _para.ToString().Trim();
        _para.Clear(); _pendingSpace = false;
        if (p.Length > 0) _paras.Add((p, _heading, _size));
        _heading = 0; _size = 0;
    }

    public override string ToString()
    {
        Flush();
        bool explicitHeadings = _paras.Any(p => p.Heading > 0);
        double body = _paras.Where(p => p.Size > 0).GroupBy(p => Math.Round(p.Size, 1)).OrderByDescending(g => g.Sum(p => p.Text.Length))
            .Select(g => g.Key).FirstOrDefault();
        var sb = new System.Text.StringBuilder();
        foreach (var (text, heading, size) in _paras)
        {
            int h = heading;
            if (!explicitHeadings && h == 0 && body > 0 && size > 0 && text.Length <= 200)
                h = size >= body * 1.8 ? 1 : size >= body * 1.4 ? 2 : size >= body * 1.1 ? 3 : 0;
            if (h > 0) sb.Append('#', h).Append(' ');
            sb.Append(text).Append('\n');
        }
        _paras.Clear();
        return sb.ToString().TrimEnd('\n');
    }
}
