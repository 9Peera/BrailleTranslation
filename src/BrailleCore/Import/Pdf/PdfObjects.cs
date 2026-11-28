using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ThaiBraille.Core.Import.Pdf;

public sealed record PdfName(string Value) { public override string ToString() => "/" + Value; }
public sealed record PdfRef(int Num, int Gen);
public sealed class PdfString { public byte[] Bytes = Array.Empty<byte>(); public override string ToString() => Encoding.Latin1.GetString(Bytes); }
public sealed class PdfArray : List<object?> { }
public sealed class PdfDict : Dictionary<string, object?>
{
    public object? Get(string k) => TryGetValue(k, out var v) ? v : null;
}
public sealed class PdfStream
{
    public PdfDict Dict = new();
    public byte[] Raw = Array.Empty<byte>();
}
public sealed class PdfOperator { public string Op = ""; public override string ToString() => Op; }

/// <summary>Tokenizer/parser for PDF objects and content streams.</summary>
public sealed class PdfLexer
{
    private readonly byte[] _b;
    public int Pos;
    public PdfLexer(byte[] bytes, int pos = 0) { _b = bytes; Pos = pos; }
    public bool End => Pos >= _b.Length;

    public static bool IsWhite(byte c) => c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32;
    public static bool IsDelim(byte c) => c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%';

    public void SkipWhite()
    {
        while (Pos < _b.Length)
        {
            byte c = _b[Pos];
            if (IsWhite(c)) { Pos++; continue; }
            if (c == '%') { while (Pos < _b.Length && _b[Pos] != 10 && _b[Pos] != 13) Pos++; continue; }
            break;
        }
    }

    /// <summary>Next object; in content streams operators come back as PdfOperator. Returns null at the end.</summary>
    public object? Next(bool content = false)
    {
        SkipWhite();
        if (Pos >= _b.Length) return null;
        byte c = _b[Pos];
        switch (c)
        {
            case (byte)'/': return Name();
            case (byte)'(': return Literal();
            case (byte)'[': { Pos++; var a = new PdfArray(); while (true) { SkipWhite(); if (Pos >= _b.Length) return a; if (_b[Pos] == ']') { Pos++; return a; } a.Add(Value(content)); } }
            case (byte)']': Pos++; return new PdfOperator { Op = "]" };
            case (byte)'<':
                if (Pos + 1 < _b.Length && _b[Pos + 1] == '<')
                {
                    Pos += 2; var d = new PdfDict();
                    while (true)
                    {
                        SkipWhite();
                        if (Pos >= _b.Length) return d;
                        if (_b[Pos] == '>' && Pos + 1 < _b.Length && _b[Pos + 1] == '>') { Pos += 2; return d; }
                        var k = Next(content);
                        if (k is PdfName n) d[n.Value] = Value(content);
                        else if (k == null) return d;
                    }
                }
                return Hex();
            case (byte)'>': Pos++; return new PdfOperator { Op = ">" };
            case (byte)'{': case (byte)'}': Pos++; return new PdfOperator { Op = ((char)c).ToString() };
        }
        if (c == '+' || c == '-' || c == '.' || (c >= '0' && c <= '9')) return Number();
        int s = Pos;
        while (Pos < _b.Length && !IsWhite(_b[Pos]) && !IsDelim(_b[Pos])) Pos++;
        if (Pos == s) { Pos++; return new PdfOperator { Op = ((char)c).ToString() }; }
        var word = Encoding.ASCII.GetString(_b, s, Pos - s);
        switch (word)
        {
            case "true": return true;
            case "false": return false;
            case "null": return null;
        }
        return new PdfOperator { Op = word };
    }

    /// <summary>A value, with "n g R" folded into a reference (not in content streams).</summary>
    public object? Value(bool content = false)
    {
        var v = Next(content);
        if (!content && v is double d && d == Math.Floor(d) && d >= 0)
        {
            int save = Pos;
            var g = Next();
            if (g is double gd && gd == Math.Floor(gd))
            {
                int save2 = Pos;
                var r = Next();
                if (r is PdfOperator op && op.Op == "R") return new PdfRef((int)d, (int)gd);
                Pos = save2;
            }
            Pos = save;
        }
        return v;
    }

    private PdfName Name()
    {
        Pos++;
        var sb = new List<byte>();
        while (Pos < _b.Length && !IsWhite(_b[Pos]) && !IsDelim(_b[Pos]))
        {
            if (_b[Pos] == '#' && Pos + 2 < _b.Length && IsHex(_b[Pos + 1]) && IsHex(_b[Pos + 2]))
            { sb.Add((byte)(HexVal(_b[Pos + 1]) * 16 + HexVal(_b[Pos + 2]))); Pos += 3; continue; }
            sb.Add(_b[Pos++]);
        }
        return new PdfName(Encoding.UTF8.GetString(sb.ToArray()));
    }

    private object Number()
    {
        int s = Pos; Pos++;
        while (Pos < _b.Length && (_b[Pos] == '.' || (_b[Pos] >= '0' && _b[Pos] <= '9') || _b[Pos] == '-')) Pos++;
        var t = Encoding.ASCII.GetString(_b, s, Pos - s);
        if (t.IndexOf('-', 1) > 0) t = t.Substring(0, t.IndexOf('-', 1));   // "1--2" seen in broken files
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0.0;
    }

    private PdfString Literal()
    {
        Pos++;
        var o = new List<byte>(); int depth = 1;
        while (Pos < _b.Length)
        {
            byte c = _b[Pos++];
            if (c == '\\' && Pos < _b.Length)
            {
                byte e = _b[Pos++];
                switch (e)
                {
                    case (byte)'n': o.Add(10); break;
                    case (byte)'r': o.Add(13); break;
                    case (byte)'t': o.Add(9); break;
                    case (byte)'b': o.Add(8); break;
                    case (byte)'f': o.Add(12); break;
                    case 13: if (Pos < _b.Length && _b[Pos] == 10) Pos++; break;
                    case 10: break;
                    default:
                        if (e >= '0' && e <= '7')
                        {
                            int v = e - '0';
                            for (int k = 0; k < 2 && Pos < _b.Length && _b[Pos] >= '0' && _b[Pos] <= '7'; k++) v = v * 8 + (_b[Pos++] - '0');
                            o.Add((byte)v);
                        }
                        else o.Add(e);
                        break;
                }
                continue;
            }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) break;
            o.Add(c);
        }
        return new PdfString { Bytes = o.ToArray() };
    }

    private PdfString Hex()
    {
        Pos++;
        var o = new List<byte>(); int hi = -1;
        while (Pos < _b.Length && _b[Pos] != '>')
        {
            byte c = _b[Pos++];
            if (!IsHex(c)) continue;
            if (hi < 0) hi = HexVal(c); else { o.Add((byte)(hi * 16 + HexVal(c))); hi = -1; }
        }
        Pos++;
        if (hi >= 0) o.Add((byte)(hi * 16));
        return new PdfString { Bytes = o.ToArray() };
    }

    public static bool IsHex(byte c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    public static int HexVal(byte c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    /// <summary>Inline image data after ID: skips to the EI that ends it.</summary>
    public void SkipInlineImage()
    {
        Pos++;
        while (Pos + 2 < _b.Length)
        {
            if (_b[Pos] == 'E' && _b[Pos + 1] == 'I' && IsWhite(_b[Pos - 1]) && (Pos + 2 >= _b.Length || IsWhite(_b[Pos + 2]) || IsDelim(_b[Pos + 2])))
            { Pos += 2; return; }
            Pos++;
        }
        Pos = _b.Length;
    }
}

/// <summary>Stream filters (decoding only).</summary>
public static class PdfFilters
{
    public static readonly HashSet<string> ImageCodecs = new() { "DCTDecode", "DCT", "JPXDecode", "CCITTFaxDecode", "CCF", "JBIG2Decode" };

    /// <summary>Applies filters until an image codec is met (returned in Codec, data left encoded with it).</summary>
    public static byte[] Decode(PdfStream s, Func<object?, object?> resolve, out string? codec, out PdfDict? codecParms)
    {
        codec = null; codecParms = null;
        var filters = new List<string>(); var parms = new List<PdfDict?>();
        var f = resolve(s.Dict.Get("Filter") ?? s.Dict.Get("F"));
        var p = resolve(s.Dict.Get("DecodeParms") ?? s.Dict.Get("DP"));
        if (f is PdfName fn) { filters.Add(fn.Value); parms.Add(resolve(p) as PdfDict); }
        else if (f is PdfArray fa)
            for (int i = 0; i < fa.Count; i++)
            {
                if (resolve(fa[i]) is PdfName n) filters.Add(n.Value);
                parms.Add(p is PdfArray pa && i < pa.Count ? resolve(pa[i]) as PdfDict : null);
            }
        var data = s.Raw;
        for (int i = 0; i < filters.Count; i++)
        {
            var name = filters[i];
            if (ImageCodecs.Contains(name)) { codec = name; codecParms = parms[i]; return data; }
            data = name switch
            {
                "FlateDecode" or "Fl" => Predict(Inflate(data), parms[i]),
                "LZWDecode" or "LZW" => Predict(Lzw(data, parms[i]), parms[i]),
                "ASCIIHexDecode" or "AHx" => AsciiHex(data),
                "ASCII85Decode" or "A85" => Ascii85(data),
                "RunLengthDecode" or "RL" => RunLength(data),
                "Crypt" => data,
                _ => throw new NotSupportedException("PDF filter " + name),
            };
        }
        return data;
    }

    public static byte[] Inflate(byte[] data)
    {
        using var outMs = new MemoryStream();
        foreach (var skip in new[] { 0, 2 })
        {
            outMs.SetLength(0);
            try
            {
                using var inMs = new MemoryStream(data, skip, Math.Max(0, data.Length - skip));
                using Stream z = skip == 0 ? new ZLibStream(inMs, CompressionMode.Decompress) : new DeflateStream(inMs, CompressionMode.Decompress);
                var buf = new byte[65536]; int n;
                while ((n = z.Read(buf, 0, buf.Length)) > 0) outMs.Write(buf, 0, n);
                return outMs.ToArray();
            }
            catch (InvalidDataException) { if (outMs.Length > 0) return outMs.ToArray(); }
        }
        return outMs.ToArray();
    }

    private static int Int(PdfDict? d, string k, int def) => d?.Get(k) is double v ? (int)v : def;

    public static byte[] Predict(byte[] data, PdfDict? parms)
    {
        int pred = Int(parms, "Predictor", 1);
        if (pred < 2) return data;
        int colors = Int(parms, "Colors", 1), bpc = Int(parms, "BitsPerComponent", 8), cols = Int(parms, "Columns", 1);
        int bpp = Math.Max(1, (colors * bpc + 7) / 8), row = (colors * bpc * cols + 7) / 8;
        var o = new MemoryStream();
        if (pred == 2)
        {
            for (int r = 0; r + row <= data.Length; r += row)
            {
                var line = new byte[row]; Array.Copy(data, r, line, 0, row);
                if (bpc == 8) for (int i = bpp; i < row; i++) line[i] = (byte)(line[i] + line[i - bpp]);
                o.Write(line, 0, row);
            }
            return o.ToArray();
        }
        var prev = new byte[row];
        int pos = 0;
        while (pos < data.Length)
        {
            int type = data[pos++];
            var cur = new byte[row];
            int n = Math.Min(row, data.Length - pos);
            Array.Copy(data, pos, cur, 0, n); pos += row;
            for (int i = 0; i < row; i++)
            {
                int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                cur[i] = type switch
                {
                    1 => (byte)(cur[i] + a),
                    2 => (byte)(cur[i] + b),
                    3 => (byte)(cur[i] + ((a + b) >> 1)),
                    4 => (byte)(cur[i] + Paeth(a, b, c)),
                    _ => cur[i],
                };
            }
            o.Write(cur, 0, row);
            prev = cur;
        }
        return o.ToArray();
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    public static byte[] AsciiHex(byte[] d)
    {
        var o = new List<byte>(); int hi = -1;
        foreach (var c in d)
        {
            if (c == '>') break;
            if (!PdfLexer.IsHex(c)) continue;
            if (hi < 0) hi = PdfLexer.HexVal(c); else { o.Add((byte)(hi * 16 + PdfLexer.HexVal(c))); hi = -1; }
        }
        if (hi >= 0) o.Add((byte)(hi * 16));
        return o.ToArray();
    }

    public static byte[] Ascii85(byte[] d)
    {
        var o = new List<byte>(); uint acc = 0; int n = 0;
        int i = 0;
        if (d.Length > 1 && d[0] == '<' && d[1] == '~') i = 2;
        for (; i < d.Length; i++)
        {
            byte c = d[i];
            if (c == '~') break;
            if (PdfLexer.IsWhite(c)) continue;
            if (c == 'z' && n == 0) { o.AddRange(new byte[4]); continue; }
            if (c < '!' || c > 'u') continue;
            acc = acc * 85 + (uint)(c - '!'); n++;
            if (n == 5) { o.Add((byte)(acc >> 24)); o.Add((byte)(acc >> 16)); o.Add((byte)(acc >> 8)); o.Add((byte)acc); acc = 0; n = 0; }
        }
        if (n > 0)
        {
            for (int k = n; k < 5; k++) acc = acc * 85 + 84;
            for (int k = 0; k < n - 1; k++) o.Add((byte)(acc >> (24 - 8 * k)));
        }
        return o.ToArray();
    }

    public static byte[] RunLength(byte[] d)
    {
        var o = new List<byte>(); int i = 0;
        while (i < d.Length)
        {
            int len = d[i++];
            if (len == 128) break;
            if (len < 128) { for (int k = 0; k <= len && i < d.Length; k++) o.Add(d[i++]); }
            else if (i < d.Length) { var b = d[i++]; for (int k = 0; k < 257 - len; k++) o.Add(b); }
        }
        return o.ToArray();
    }

    public static byte[] Lzw(byte[] d, PdfDict? parms)
    {
        int early = Int(parms, "EarlyChange", 1);
        var o = new List<byte>();
        var dict = new List<byte[]>();
        void Reset() { dict.Clear(); for (int k = 0; k < 256; k++) dict.Add(new[] { (byte)k }); dict.Add(Array.Empty<byte>()); dict.Add(Array.Empty<byte>()); }
        Reset();
        int bits = 9; long buf = 0; int nbits = 0; byte[]? prev = null;
        foreach (var b in d)
        {
            buf = (buf << 8) | b; nbits += 8;
            while (nbits >= bits)
            {
                int code = (int)((buf >> (nbits - bits)) & ((1 << bits) - 1)); nbits -= bits;
                if (code == 256) { Reset(); bits = 9; prev = null; continue; }
                if (code == 257) return o.ToArray();
                byte[] entry;
                if (code < dict.Count) entry = dict[code];
                else if (prev != null) { entry = new byte[prev.Length + 1]; prev.CopyTo(entry, 0); entry[^1] = prev[0]; }
                else return o.ToArray();
                o.AddRange(entry);
                if (prev != null)
                {
                    var ne = new byte[prev.Length + 1]; prev.CopyTo(ne, 0); ne[^1] = entry[0];
                    dict.Add(ne);
                }
                prev = entry;
                if (dict.Count + early >= (1 << bits) && bits < 12) bits++;
            }
        }
        return o.ToArray();
    }
}
