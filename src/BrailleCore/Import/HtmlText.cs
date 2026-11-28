using System.Net;
using System.Text;

namespace ThaiBraille.Core.Import;

/// <summary>
/// HTML / XHTML / DTBook to paragraph text without an HTML library: a forgiving tag scanner that knows which
/// elements start paragraphs and headings. Scripts, styles, page numbers and navigation are left out;
/// image alt text is kept in brackets.
/// </summary>
public static class HtmlText
{
    private static readonly HashSet<string> Block = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "li", "dt", "dd", "tr", "blockquote", "pre", "section", "article", "aside",
        "header", "footer", "figure", "figcaption", "caption", "table", "ul", "ol", "dl", "hr", "address", "main",
        // DTBook (DAISY 3)
        "level", "level1", "level2", "level3", "level4", "level5", "level6", "list", "line", "linegroup",
        "sidebar", "note", "annotation", "prodnote", "imggroup", "poem", "author", "byline", "dateline",
        "frontmatter", "bodymatter", "rearmatter", "docauthor", "bridgehead", "epigraph", "lic", "noteref",
    };

    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "math", "nav", "pagenum", "object", "iframe",
    };

    public static (string Title, string Text) Convert(string html, string? fallbackTitle = null, IReadOnlyDictionary<string, double>? classSizes = null)
    {
        var tb = new TextBuilder();
        string title = "";
        int skipDepth = 0; string? skipTag = null;
        bool inTitle = false; var titleSb = new StringBuilder();
        int i = 0, n = html.Length;
        while (i < n)
        {
            char c = html[i];
            if (c != '<')
            {
                int next = html.IndexOf('<', i);
                if (next < 0) next = n;
                var raw = html.Substring(i, next - i);
                if (inTitle) titleSb.Append(raw);
                else if (skipDepth == 0) tb.Text(WebUtility.HtmlDecode(raw));
                i = next;
                continue;
            }
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                int e = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = e < 0 ? n : e + 3; continue;
            }
            if (string.CompareOrdinal(html, i, "<![CDATA[", 0, 9) == 0)
            {
                int e = html.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                var cdata = html.Substring(i + 9, (e < 0 ? n : e) - i - 9);
                if (skipDepth == 0) tb.Text(cdata);
                i = e < 0 ? n : e + 3; continue;
            }
            if (i + 1 < n && (html[i + 1] == '!' || html[i + 1] == '?'))
            {
                int e = html.IndexOf('>', i);
                i = e < 0 ? n : e + 1; continue;
            }
            int end = TagEnd(html, i);
            var tag = html.Substring(i + 1, end - i - 1);
            i = end + 1;
            bool closing = tag.StartsWith('/');
            var name = TagName(closing ? tag.Substring(1) : tag);
            if (name.Length == 0) continue;
            bool selfClosing = tag.EndsWith('/');

            if (skipDepth > 0)
            {
                if (string.Equals(name, skipTag, StringComparison.OrdinalIgnoreCase))
                {
                    if (closing) skipDepth--; else if (!selfClosing) skipDepth++;
                }
                continue;
            }
            if (name.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                if (!closing && !selfClosing) { inTitle = true; titleSb.Clear(); }
                else if (inTitle) { inTitle = false; title = WebUtility.HtmlDecode(titleSb.ToString()).Trim(); }
                continue;
            }
            if (!closing && !selfClosing && Skip.Contains(name)) { skipDepth = 1; skipTag = name; continue; }
            if (!closing && Attr(tag, "aria-hidden") == "true" && !selfClosing && !Block.Contains(name)) { skipDepth = 1; skipTag = name; continue; }
            if (!closing && (Attr(tag, "epub:type") ?? "").Contains("pagebreak")) { if (!selfClosing) { skipDepth = 1; skipTag = name; } continue; }

            if (!closing)
            {
                if (classSizes != null && Attr(tag, "class") is string cls)
                    foreach (var c1 in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        if (classSizes.TryGetValue(c1, out var pt)) tb.NoteSize(pt);
                if (Attr(tag, "style") is string style && Css.FontSize(style) is double spt) tb.NoteSize(spt);
            }
            int level = HeadingLevel(name);
            if (level > 0)
            {
                if (closing) tb.Break(); else tb.Heading(level);
                continue;
            }
            if (name.Equals("img", StringComparison.OrdinalIgnoreCase) || name.Equals("area", StringComparison.OrdinalIgnoreCase))
            {
                var alt = Attr(tag, "alt");
                if (!string.IsNullOrWhiteSpace(alt)) tb.Text(" [ภาพ: " + WebUtility.HtmlDecode(alt).Trim() + "] ");
                continue;
            }
            if (Block.Contains(name)) { tb.Break(); continue; }
            if (name.Equals("td", StringComparison.OrdinalIgnoreCase) || name.Equals("th", StringComparison.OrdinalIgnoreCase)) tb.Text(" ");
        }
        var text = tb.ToString();
        if (title.Length == 0)
        {
            var firstHeading = text.Split('\n').FirstOrDefault(l => l.StartsWith('#'));
            title = firstHeading?.TrimStart('#', ' ') ?? fallbackTitle ?? "";
        }
        return (title, text);
    }

    public static int HeadingLevel(string name)
    {
        if (name.Length == 2 && (name[0] == 'h' || name[0] == 'H') && name[1] >= '1' && name[1] <= '6') return name[1] - '0';
        if (name.Equals("hd", StringComparison.OrdinalIgnoreCase)) return 3;   // DTBook generic heading
        if (name.Equals("doctitle", StringComparison.OrdinalIgnoreCase)) return 1;
        return 0;
    }

    private static int TagEnd(string s, int start)
    {
        char quote = '\0';
        for (int i = start + 1; i < s.Length; i++)
        {
            char c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c == '"' || c == '\'') quote = c;
            else if (c == '>') return i;
        }
        return s.Length - 1;
    }

    private static string TagName(string tag)
    {
        int j = 0;
        while (j < tag.Length && !char.IsWhiteSpace(tag[j]) && tag[j] != '/' && tag[j] != '>') j++;
        var name = tag.Substring(0, j);
        int colon = name.IndexOf(':');
        return colon >= 0 ? name.Substring(colon + 1) : name;   // xhtml:p, dtb:level1
    }

    public static string? Attr(string tag, string name)
    {
        int i = 0;
        while ((i = tag.IndexOf(name, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = i > 0 && (char.IsWhiteSpace(tag[i - 1]));
            int j = i + name.Length;
            while (j < tag.Length && char.IsWhiteSpace(tag[j])) j++;
            if (startOk && j < tag.Length && tag[j] == '=')
            {
                j++;
                while (j < tag.Length && char.IsWhiteSpace(tag[j])) j++;
                if (j >= tag.Length) return "";
                char q = tag[j];
                if (q == '"' || q == '\'')
                {
                    int e = tag.IndexOf(q, j + 1);
                    return e < 0 ? tag.Substring(j + 1) : tag.Substring(j + 1, e - j - 1);
                }
                int k = j;
                while (k < tag.Length && !char.IsWhiteSpace(tag[k]) && tag[k] != '>' && tag[k] != '/') k++;
                return tag.Substring(j, k - j);
            }
            i = j;
        }
        return null;
    }

    /// <summary>Reads an (X)HTML file honouring a BOM or a declared charset (UTF-8, TIS-620/Windows-874).</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 2048)).ToLowerInvariant();
        bool thai = head.Contains("tis-620") || head.Contains("windows-874") || head.Contains("iso-8859-11") || head.Contains("x-windows-874");
        if (!thai)
        {
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { }
        }
        return Thai874.Decode(bytes);
    }
}

/// <summary>Just enough CSS to know each class's font size (for documents that mark headings only by size).</summary>
public static class Css
{
    public static Dictionary<string, double> ClassSizes(string css)
    {
        var d = new Dictionary<string, double>(StringComparer.Ordinal);
        css = System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(css, @"([^{}]+)\{([^}]*)\}"))
        {
            if (FontSize(m.Groups[2].Value) is not double size) continue;
            foreach (var sel in m.Groups[1].Value.Split(','))
            {
                var cm = System.Text.RegularExpressions.Regex.Match(sel.Trim(), @"^[a-zA-Z0-9]*\.([A-Za-z0-9_-]+)$");
                if (cm.Success) d[cm.Groups[1].Value] = size;
            }
        }
        return d;
    }

    /// <summary>font-size in points from a declaration block (pt, px, em/rem against 12pt, %).</summary>
    public static double? FontSize(string decl)
    {
        var m = System.Text.RegularExpressions.Regex.Match(decl, @"font-size\s*:\s*([0-9.]+)\s*(pt|px|em|rem|%)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        return m.Groups[2].Value.ToLowerInvariant() switch { "px" => v * 0.75, "em" or "rem" => v * 12, "%" => v / 100 * 12, _ => v };
    }
}

/// <summary>TIS-620 / Windows-874 (Thai is U+0E01..U+0E5B at 0xA1..0xFB) without an encoding provider.</summary>
public static class Thai874
{
    public static string Decode(byte[] bytes) => Decode(bytes, 0, bytes.Length);

    public static string Decode(byte[] bytes, int offset, int count)
    {
        var sb = new StringBuilder(count);
        for (int i = offset; i < offset + count; i++) sb.Append(Char(bytes[i]));
        return sb.ToString();
    }

    public static char Char(byte b)
    {
        if (b < 0x80) return (char)b;
        if (b == 0x80) return '€';
        if (b == 0x85) return '…';
        if (b >= 0x91 && b <= 0x97) return "‘’“”•–—"[b - 0x91];
        if (b == 0xA0) return ' ';
        if ((b >= 0xA1 && b <= 0xDA) || (b >= 0xDF && b <= 0xFB)) return (char)(0x0E01 + b - 0xA1);
        return '�';
    }
}
