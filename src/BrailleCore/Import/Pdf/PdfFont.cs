using System.Text;

namespace ThaiBraille.Core.Import.Pdf;

/// <summary>ToUnicode / encoding CMap: code space ranges, code → text (bfchar/bfrange) and code → CID (cidchar/cidrange).</summary>
public sealed class CMap
{
    public readonly List<(int Len, uint Lo, uint Hi)> CodeSpace = new();
    public readonly Dictionary<(int, uint), string> ToText = new();
    public readonly Dictionary<(int, uint), int> ToCid = new();
    public readonly List<(int Len, uint Lo, uint Hi, int Cid)> CidRanges = new();

    public static CMap Parse(byte[] data)
    {
        var m = new CMap();
        var lx = new PdfLexer(data);
        var stack = new List<object?>();
        while (true)
        {
            var t = lx.Next(content: true);
            if (t == null && lx.End) break;
            if (t is not PdfOperator op) { stack.Add(t); continue; }
            switch (op.Op)
            {
                case "endcodespacerange":
                    for (int i = 0; i + 1 < stack.Count; i += 2)
                        if (stack[i] is PdfString a && stack[i + 1] is PdfString b) m.CodeSpace.Add((a.Bytes.Length, Num(a.Bytes), Num(b.Bytes)));
                    break;
                case "endbfchar":
                    for (int i = 0; i + 1 < stack.Count; i += 2)
                        if (stack[i] is PdfString a) m.ToText[(a.Bytes.Length, Num(a.Bytes))] = Utf16(stack[i + 1]);
                    break;
                case "endbfrange":
                    for (int i = 0; i + 2 < stack.Count; i += 3)
                    {
                        if (stack[i] is not PdfString lo || stack[i + 1] is not PdfString hi) continue;
                        uint l = Num(lo.Bytes), h = Num(hi.Bytes);
                        if (h - l > 65535) continue;
                        if (stack[i + 2] is PdfArray arr)
                            for (uint c = l; c <= h && c - l < arr.Count; c++) m.ToText[(lo.Bytes.Length, c)] = Utf16(arr[(int)(c - l)]);
                        else if (stack[i + 2] is PdfString dst && dst.Bytes.Length > 0)
                        {
                            var bytes = (byte[])dst.Bytes.Clone();
                            for (uint c = l; c <= h; c++)
                            {
                                m.ToText[(lo.Bytes.Length, c)] = Encoding.BigEndianUnicode.GetString(bytes);
                                for (int k = bytes.Length - 1; k >= 0; k--) { if (++bytes[k] != 0) break; }
                            }
                        }
                    }
                    break;
                case "endcidchar":
                    for (int i = 0; i + 1 < stack.Count; i += 2)
                        if (stack[i] is PdfString a && stack[i + 1] is double cid) m.ToCid[(a.Bytes.Length, Num(a.Bytes))] = (int)cid;
                    break;
                case "endcidrange":
                    for (int i = 0; i + 2 < stack.Count; i += 3)
                        if (stack[i] is PdfString a && stack[i + 1] is PdfString b && stack[i + 2] is double cid)
                            m.CidRanges.Add((a.Bytes.Length, Num(a.Bytes), Num(b.Bytes), (int)cid));
                    break;
            }
            if (op.Op.StartsWith("end") || op.Op.StartsWith("begin") || op.Op == "def" || op.Op == "findresource" || op.Op == "usecmap") stack.Clear();
        }
        return m;
    }

    private static string Utf16(object? o) => o is PdfString s ? Encoding.BigEndianUnicode.GetString(s.Bytes) : "";

    public static uint Num(byte[] b) { uint v = 0; foreach (var x in b) v = (v << 8) | x; return v; }

    /// <summary>Length in bytes of the code starting at b[i], from the code space (default: the given length).</summary>
    public int CodeLength(byte[] b, int i, int fallback)
    {
        if (CodeSpace.Count == 0) return fallback;
        for (int len = 1; len <= 4 && i + len <= b.Length; len++)
        {
            uint v = 0; for (int k = 0; k < len; k++) v = (v << 8) | b[i + k];
            foreach (var r in CodeSpace) if (r.Len == len && v >= r.Lo && v <= r.Hi) return len;
        }
        return fallback;
    }

    public int? Cid(int len, uint code)
    {
        if (ToCid.TryGetValue((len, code), out var c)) return c;
        foreach (var r in CidRanges) if (r.Len == len && code >= r.Lo && code <= r.Hi) return r.Cid + (int)(code - r.Lo);
        return null;
    }
}

/// <summary>What text extraction needs of a font: code splitting, Unicode text and glyph widths.</summary>
public sealed class PdfFont
{
    public bool Composite;
    public CMap? ToUnicode;
    public CMap? Encoding;          // composite fonts with an embedded CMap
    public string BaseFont = "";
    public int FirstChar;
    public double[] Widths = Array.Empty<double>();
    public double MissingWidth = 500, DefaultWidth = 1000;
    public readonly Dictionary<int, double> CidWidths = new();
    public readonly Dictionary<int, string> Differences = new();
    public bool Symbolic;
    public double Type3Scale = 0.001;

    public static PdfFont Load(PdfDict? f, PdfDocument doc)
    {
        var font = new PdfFont();
        if (f == null) return font;
        font.BaseFont = (doc.Resolve(f.Get("BaseFont")) as PdfName)?.Value ?? "";
        var subtype = (doc.Resolve(f.Get("Subtype")) as PdfName)?.Value;
        if (doc.Resolve(f.Get("ToUnicode")) is PdfStream tu)
        {
            try { font.ToUnicode = CMap.Parse(PdfFilters.Decode(tu, doc.Resolve, out _, out _)); } catch { }
        }
        if (subtype == "Type0")
        {
            font.Composite = true;
            var enc = doc.Resolve(f.Get("Encoding"));
            if (enc is PdfStream es) { try { font.Encoding = CMap.Parse(PdfFilters.Decode(es, doc.Resolve, out _, out _)); } catch { } }
            if (doc.Resolve(f.Get("DescendantFonts")) is PdfArray df && df.Count > 0 && doc.Resolve(df[0]) is PdfDict cid)
            {
                if (doc.Resolve(cid.Get("DW")) is double dw) font.DefaultWidth = dw;
                if (doc.Resolve(cid.Get("W")) is PdfArray w)
                {
                    for (int i = 0; i < w.Count;)
                    {
                        if (doc.Resolve(w[i]) is not double c1) { i++; continue; }
                        var next = i + 1 < w.Count ? doc.Resolve(w[i + 1]) : null;
                        if (next is PdfArray ws)
                        {
                            for (int k = 0; k < ws.Count; k++) if (doc.Resolve(ws[k]) is double wv) font.CidWidths[(int)c1 + k] = wv;
                            i += 2;
                        }
                        else if (next is double c2 && i + 2 < w.Count && doc.Resolve(w[i + 2]) is double wv2)
                        {
                            for (int c = (int)c1; c <= (int)c2 && c - c1 < 65536; c++) font.CidWidths[c] = wv2;
                            i += 3;
                        }
                        else i++;
                    }
                }
            }
            return font;
        }
        if (doc.Resolve(f.Get("FirstChar")) is double fc) font.FirstChar = (int)fc;
        if (doc.Resolve(f.Get("Widths")) is PdfArray wa) font.Widths = wa.Select(x => doc.Resolve(x) as double? ?? 0).ToArray();
        if (doc.Resolve(f.Get("FontDescriptor")) is PdfDict fd)
        {
            if (doc.Resolve(fd.Get("MissingWidth")) is double mw) font.MissingWidth = mw;
            if (doc.Resolve(fd.Get("Flags")) is double flags) font.Symbolic = ((int)flags & 4) != 0;
        }
        if (subtype == "Type3" && doc.Resolve(f.Get("FontMatrix")) is PdfArray fm && fm.Count > 0 && doc.Resolve(fm[0]) is double sc) font.Type3Scale = sc;
        if (doc.Resolve(f.Get("Encoding")) is PdfDict ed && doc.Resolve(ed.Get("Differences")) is PdfArray diffs)
        {
            int code = 0;
            foreach (var x in diffs)
            {
                var v = doc.Resolve(x);
                if (v is double d) code = (int)d;
                else if (v is PdfName n) font.Differences[code++] = n.Value;
            }
        }
        return font;
    }

    /// <summary>Splits a shown string into (code, byte length).</summary>
    public IEnumerable<(uint Code, int Len)> Codes(byte[] b)
    {
        int i = 0;
        while (i < b.Length)
        {
            int len = !Composite ? 1 : (Encoding ?? ToUnicode)?.CodeLength(b, i, 2) ?? 2;
            if (Composite && Encoding == null && ToUnicode != null && ToUnicode.CodeSpace.Count == 0) len = 2;
            len = Math.Min(len, b.Length - i);
            uint v = 0; for (int k = 0; k < len; k++) v = (v << 8) | b[i + k];
            yield return (v, len);
            i += len;
        }
    }

    /// <summary>Glyph width in text space units (1/1000 em for normal fonts).</summary>
    public double Width(uint code, int len)
    {
        if (Composite)
        {
            int cid = Encoding?.Cid(len, code) ?? (int)code;
            return CidWidths.TryGetValue(cid, out var w) ? w : DefaultWidth;
        }
        int idx = (int)code - FirstChar;
        if (idx >= 0 && idx < Widths.Length && Widths[idx] > 0) return Type3Scale != 0.001 ? Widths[idx] * Type3Scale * 1000 : Widths[idx];
        return MissingWidth;
    }

    public string Text(uint code, int len)
    {
        if (ToUnicode != null && ToUnicode.ToText.TryGetValue((len, code), out var t)) return t;
        if (Composite) return "�";
        if (Differences.TryGetValue((int)code, out var glyph)) { var g = GlyphNames.ToUnicode(glyph); if (g != null) return g; }
        byte c = (byte)code;
        if (c < 0x20) return c == 9 || c == 10 || c == 13 ? " " : "";
        if (c < 0x80) return ((char)c).ToString();
        // No ToUnicode: Thai PDFs from old software use TIS-620 positions; otherwise WinAnsi.
        var thai = Thai874.Char(c);
        if (thai >= 'ก' && thai <= '๛') return thai.ToString();
        return WinAnsi(c);
    }

    private static string WinAnsi(byte c)
    {
        const string hi = "€�‚ƒ„…†‡ˆ‰Š‹Œ�Ž��‘’“”•–—˜™š›œ�žŸ";
        if (c >= 0x80 && c < 0xA0) return hi[c - 0x80].ToString();
        return ((char)c).ToString();
    }
}

/// <summary>The few glyph names that matter for text (uniXXXX, letters, digits, punctuation).</summary>
public static class GlyphNames
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["space"] = " ", ["period"] = ".", ["comma"] = ",", ["colon"] = ":", ["semicolon"] = ";", ["hyphen"] = "-",
        ["quotesingle"] = "'", ["quotedbl"] = "\"", ["parenleft"] = "(", ["parenright"] = ")", ["slash"] = "/",
        ["question"] = "?", ["exclam"] = "!", ["percent"] = "%", ["ampersand"] = "&", ["endash"] = "–", ["emdash"] = "—",
        ["quoteleft"] = "‘", ["quoteright"] = "’", ["quotedblleft"] = "“", ["quotedblright"] = "”", ["bullet"] = "•",
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9",
        ["fi"] = "fi", ["fl"] = "fl", ["ellipsis"] = "…", ["numbersign"] = "#", ["dollar"] = "$", ["plus"] = "+", ["equal"] = "=", ["at"] = "@",
        ["bracketleft"] = "[", ["bracketright"] = "]", ["underscore"] = "_", ["asterisk"] = "*", ["less"] = "<", ["greater"] = ">",
    };

    public static string? ToUnicode(string name)
    {
        if (Names.TryGetValue(name, out var v)) return v;
        if (name.Length == 1 && char.IsLetter(name[0])) return name;
        if (name.StartsWith("uni") && name.Length >= 7 && int.TryParse(name.AsSpan(3, 4), System.Globalization.NumberStyles.HexNumber, null, out var u)) return ((char)u).ToString();
        if (name.StartsWith("u") && name.Length >= 5 && int.TryParse(name.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var u2) && u2 < 0x110000) return char.ConvertFromUtf32(u2);
        return null;
    }
}
