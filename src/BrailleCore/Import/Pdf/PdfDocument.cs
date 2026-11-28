using System.Text;

namespace ThaiBraille.Core.Import.Pdf;

/// <summary>
/// Minimal PDF reader for text extraction. Objects are located by scanning for "n g obj" (robust to broken or
/// missing xref tables; later definitions win, as incremental updates intend) plus object streams.
/// </summary>
public sealed class PdfDocument
{
    private readonly byte[] _b;
    private readonly Dictionary<int, int> _offsets = new();
    private readonly Dictionary<int, (int Stream, int Index)> _inStreams = new();
    private readonly Dictionary<int, object?> _cache = new();
    public PdfDict Trailer { get; } = new();
    public bool Encrypted { get; private set; }

    public PdfDocument(byte[] bytes)
    {
        _b = bytes;
        if (bytes.Length < 8 || Encoding.ASCII.GetString(bytes, 0, Math.Min(1024, bytes.Length)).IndexOf("%PDF-", StringComparison.Ordinal) < 0)
            throw new InvalidDataException("ไม่ใช่ไฟล์ PDF");
        ScanObjects();
        ReadTrailers();
        IndexObjectStreams();
    }

    private void ScanObjects()
    {
        // pattern: <digits> <ws> <digits> <ws> "obj"
        for (int i = 0; i + 3 < _b.Length; i++)
        {
            if (_b[i] != 'o' || _b[i + 1] != 'b' || _b[i + 2] != 'j') continue;
            if (i + 3 < _b.Length && !PdfLexer.IsWhite(_b[i + 3]) && !PdfLexer.IsDelim(_b[i + 3])) continue;
            int j = i - 1;
            if (j < 0 || !PdfLexer.IsWhite(_b[j])) continue;
            while (j >= 0 && PdfLexer.IsWhite(_b[j])) j--;
            int genEnd = j; while (j >= 0 && _b[j] >= '0' && _b[j] <= '9') j--;
            if (j == genEnd || j < 0 || !PdfLexer.IsWhite(_b[j])) continue;
            while (j >= 0 && PdfLexer.IsWhite(_b[j])) j--;
            int numEnd = j; while (j >= 0 && _b[j] >= '0' && _b[j] <= '9') j--;
            if (j == numEnd) continue;
            if (j >= 0 && !PdfLexer.IsWhite(_b[j]) && !PdfLexer.IsDelim(_b[j])) continue;
            int start = j + 1;
            if (int.TryParse(Encoding.ASCII.GetString(_b, start, numEnd - start + 1), out var num)) _offsets[num] = start;
        }
    }

    private void ReadTrailers()
    {
        // classic "trailer" dictionaries, in file order (later wins)
        int i = 0;
        var t = Encoding.ASCII.GetBytes("trailer");
        while ((i = IndexOf(_b, t, i)) >= 0)
        {
            var lx = new PdfLexer(_b, i + t.Length);
            if (lx.Next() is PdfDict d) foreach (var kv in d) Trailer[kv.Key] = kv.Value;
            i += t.Length;
        }
        // cross-reference streams (PDF 1.5+)
        foreach (var num in _offsets.Keys.ToList())
        {
            if (Resolve(new PdfRef(num, 0)) is PdfStream s && (s.Dict.Get("Type") as PdfName)?.Value == "XRef")
                foreach (var kv in s.Dict) if (kv.Key is "Root" or "Info" or "Encrypt" or "ID") Trailer[kv.Key] = kv.Value;
        }
        Encrypted = Trailer.ContainsKey("Encrypt");
    }

    private void IndexObjectStreams()
    {
        foreach (var num in _offsets.Keys.ToList())
        {
            if (Resolve(new PdfRef(num, 0)) is not PdfStream s || (s.Dict.Get("Type") as PdfName)?.Value != "ObjStm") continue;
            int n = (int)(Resolve(s.Dict.Get("N")) as double? ?? 0);
            try
            {
                var data = PdfFilters.Decode(s, Resolve, out _, out _);
                var lx = new PdfLexer(data);
                for (int k = 0; k < n; k++)
                {
                    if (lx.Next() is not double objNum) break;
                    lx.Next();
                    int on = (int)objNum;
                    if (!_offsets.ContainsKey(on) && !_inStreams.ContainsKey(on)) _inStreams[on] = (num, k);
                }
            }
            catch { }
        }
    }

    private readonly Dictionary<int, (byte[] Data, int First, List<int> Offsets)> _objStms = new();

    public object? Resolve(object? o)
    {
        int guard = 0;
        while (o is PdfRef r && guard++ < 32) o = Load(r.Num);
        return o;
    }

    private object? Load(int num)
    {
        if (_cache.TryGetValue(num, out var c)) return c;
        _cache[num] = null;   // breaks reference cycles
        object? v = null;
        if (_offsets.TryGetValue(num, out var off)) v = ParseIndirect(off);
        else if (_inStreams.TryGetValue(num, out var loc)) v = FromObjectStream(loc.Stream, loc.Index);
        _cache[num] = v;
        return v;
    }

    private object? FromObjectStream(int streamNum, int index)
    {
        if (!_objStms.TryGetValue(streamNum, out var os))
        {
            if (Resolve(new PdfRef(streamNum, 0)) is not PdfStream s) return null;
            var data = PdfFilters.Decode(s, Resolve, out _, out _);
            int n = (int)(Resolve(s.Dict.Get("N")) as double? ?? 0), first = (int)(Resolve(s.Dict.Get("First")) as double? ?? 0);
            var lx = new PdfLexer(data); var offs = new List<int>();
            for (int k = 0; k < n; k++) { lx.Next(); offs.Add((int)(lx.Next() as double? ?? 0)); }
            _objStms[streamNum] = os = (data, first, offs);
        }
        if (index >= os.Offsets.Count) return null;
        return new PdfLexer(os.Data, os.First + os.Offsets[index]).Value();
    }

    private object? ParseIndirect(int off)
    {
        var lx = new PdfLexer(_b, off);
        lx.Next(); lx.Next(); lx.Next();   // n g obj
        var v = lx.Value();
        if (v is PdfDict d)
        {
            int save = lx.Pos;
            if (lx.Next() is PdfOperator op && op.Op == "stream")
            {
                int p = lx.Pos;
                if (p < _b.Length && _b[p] == 13) p++;
                if (p < _b.Length && _b[p] == 10) p++;
                int len = -1;
                var lenObj = d.Get("Length");
                if (lenObj is double ld) len = (int)ld;
                else if (lenObj is PdfRef lr && lr.Num != -1) { var rv = Load(lr.Num); if (rv is double rd) len = (int)rd; }
                if (len < 0 || p + len > _b.Length || !EndstreamNear(p + len))
                {
                    int e = IndexOf(_b, Encoding.ASCII.GetBytes("endstream"), p);
                    len = (e < 0 ? _b.Length : e) - p;
                    while (len > 0 && (_b[p + len - 1] == 10 || _b[p + len - 1] == 13)) len--;
                }
                var raw = new byte[Math.Max(0, len)];
                Array.Copy(_b, p, raw, 0, raw.Length);
                return new PdfStream { Dict = d, Raw = raw };
            }
            lx.Pos = save;
        }
        return v;
    }

    private bool EndstreamNear(int p)
    {
        var e = Encoding.ASCII.GetBytes("endstream");
        for (int k = p; k < Math.Min(_b.Length - e.Length, p + 4); k++)
        {
            bool ok = true;
            for (int m = 0; m < e.Length; m++) if (_b[k + m] != e[m]) { ok = false; break; }
            if (ok) return true;
        }
        return false;
    }

    public static int IndexOf(byte[] hay, byte[] needle, int start)
    {
        for (int i = Math.Max(0, start); i <= hay.Length - needle.Length; i++)
        {
            if (hay[i] != needle[0]) continue;
            int k = 1;
            while (k < needle.Length && hay[i + k] == needle[k]) k++;
            if (k == needle.Length) return i;
        }
        return -1;
    }

    public PdfDict? Catalog
    {
        get
        {
            if (Resolve(Trailer.Get("Root")) is PdfDict root) return root;
            foreach (var num in _offsets.Keys)
                if (Resolve(new PdfRef(num, 0)) is PdfDict d && (d.Get("Type") as PdfName)?.Value == "Catalog") return d;
            return null;
        }
    }

    public string? Title
    {
        get
        {
            if (Resolve(Trailer.Get("Info")) is PdfDict info && Resolve(info.Get("Title")) is PdfString t) return PdfTextString(t.Bytes);
            return null;
        }
    }

    public static string PdfTextString(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2).Trim();
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3).Trim();
        return Encoding.Latin1.GetString(b).Trim();
    }

    /// <summary>Pages in order with inherited Resources.</summary>
    public List<PdfPage> Pages()
    {
        var list = new List<PdfPage>();
        if (Catalog is not PdfDict cat) return list;
        Walk(Resolve(cat.Get("Pages")) as PdfDict, null, list, 0);
        return list;
    }

    private void Walk(PdfDict? node, PdfDict? inheritedRes, List<PdfPage> list, int depth)
    {
        if (node == null || depth > 64) return;
        var res = Resolve(node.Get("Resources")) as PdfDict ?? inheritedRes;
        var type = (node.Get("Type") as PdfName)?.Value;
        if (Resolve(node.Get("Kids")) is PdfArray kids && type != "Page")
        {
            foreach (var k in kids) Walk(Resolve(k) as PdfDict, res, list, depth + 1);
            return;
        }
        list.Add(new PdfPage { Dict = node, Resources = res ?? new PdfDict(), Number = list.Count + 1 });
    }

    public byte[] Contents(PdfPage page)
    {
        var c = Resolve(page.Dict.Get("Contents"));
        var ms = new MemoryStream();
        void Add(object? o)
        {
            if (Resolve(o) is PdfStream s)
            {
                try { var d = PdfFilters.Decode(s, Resolve, out _, out _); ms.Write(d, 0, d.Length); ms.WriteByte(10); } catch { }
            }
        }
        if (c is PdfArray a) foreach (var x in a) Add(x); else Add(c);
        return ms.ToArray();
    }
}

public sealed class PdfPage
{
    public PdfDict Dict = new();
    public PdfDict Resources = new();
    public int Number;
}
