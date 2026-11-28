using System.IO.Compression;

namespace ThaiBraille.Core.Import.Pdf;

/// <summary>An image ready for OCR.</summary>
public sealed record OcrImage(byte[] Data, string Mime, int Width, int Height);

/// <summary>Gets the picture of a scanned page out of the PDF without rendering: JPEG/JPEG 2000 as stored,
/// raw bitmaps as PNG, CCITT G3/G4 fax images wrapped in TIFF.</summary>
public static class PdfImages
{
    public static OcrImage? Extract(PdfStream s, PdfDocument doc, out string? problem)
    {
        problem = null;
        int w = (int)(doc.Resolve(s.Dict.Get("Width") ?? s.Dict.Get("W")) as double? ?? 0);
        int h = (int)(doc.Resolve(s.Dict.Get("Height") ?? s.Dict.Get("H")) as double? ?? 0);
        int bpc = (int)(doc.Resolve(s.Dict.Get("BitsPerComponent") ?? s.Dict.Get("BPC")) as double? ?? 8);
        bool mask = doc.Resolve(s.Dict.Get("ImageMask")) as bool? ?? false;
        if (mask) bpc = 1;
        byte[] data;
        string? codec; PdfDict? parms;
        try { data = PdfFilters.Decode(s, doc.Resolve, out codec, out parms); }
        catch (Exception ex) { problem = ex.Message; return null; }
        switch (codec)
        {
            case "DCTDecode": case "DCT": return new OcrImage(data, "image/jpeg", w, h);
            case "JPXDecode": return new OcrImage(data, "image/jp2", w, h);
            case "CCITTFaxDecode": case "CCF":
                return new OcrImage(TiffCcitt(data, w, h, parms, doc), "image/tiff", w, h);
            case "JBIG2Decode": problem = "ภาพแบบ JBIG2 ยังไม่รองรับ"; return null;
        }
        if (w <= 0 || h <= 0) { problem = "ขนาดภาพไม่ถูกต้อง"; return null; }
        var cs = doc.Resolve(s.Dict.Get("ColorSpace") ?? s.Dict.Get("CS"));
        int comps = 1; byte[]? palette = null;
        string csName = cs is PdfName n ? n.Value : cs is PdfArray a && a.Count > 0 && doc.Resolve(a[0]) is PdfName an ? an.Value : "DeviceGray";
        switch (csName)
        {
            case "DeviceRGB": case "RGB": case "CalRGB": comps = 3; break;
            case "DeviceCMYK": case "CMYK": comps = 4; break;
            case "ICCBased":
                if (cs is PdfArray ia && ia.Count > 1 && doc.Resolve(ia[1]) is PdfStream icc) comps = (int)(doc.Resolve(icc.Dict.Get("N")) as double? ?? 3);
                else comps = 3;
                break;
            case "Indexed": case "I":
                comps = 1;
                if (cs is PdfArray xa && xa.Count >= 4)
                {
                    var baseCs = doc.Resolve(xa[1]);
                    int baseComps = baseCs is PdfName bn && (bn.Value == "DeviceGray" || bn.Value == "G") ? 1 : 3;
                    var lookup = doc.Resolve(xa[3]);
                    var lut = lookup is PdfString ls ? ls.Bytes : lookup is PdfStream lst ? PdfFilters.Decode(lst, doc.Resolve, out _, out _) : Array.Empty<byte>();
                    palette = baseComps == 3 ? lut : lut.SelectMany(g => new[] { g, g, g }).ToArray();
                }
                break;
        }
        bool invert = doc.Resolve(s.Dict.Get("Decode") ?? s.Dict.Get("D")) is PdfArray dec && dec.Count >= 2 && (doc.Resolve(dec[0]) as double? ?? 0) == 1;
        // Image masks paint where a sample is 0, i.e. black in a grayscale PNG; Decode [1 0] inverts either kind.
        return new OcrImage(Png.Encode(data, w, h, bpc, comps, palette, invert), "image/png", w, h);
    }

    /// <summary>Minimal single-strip TIFF around CCITT data (compression 3 or 4), which Tesseract reads.</summary>
    private static byte[] TiffCcitt(byte[] data, int w, int h, PdfDict? parms, PdfDocument doc)
    {
        int k = (int)(doc.Resolve(parms?.Get("K")) as double? ?? 0);
        int cols = (int)(doc.Resolve(parms?.Get("Columns")) as double? ?? 1728);
        int rows = (int)(doc.Resolve(parms?.Get("Rows")) as double? ?? h);
        bool blackIs1 = doc.Resolve(parms?.Get("BlackIs1")) as bool? ?? false;
        if (w <= 0) w = cols; if (h <= 0) h = rows;
        var ms = new MemoryStream();
        var bw = new BinaryWriter(ms);
        bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42); bw.Write(8u);
        var tags = new List<(ushort Tag, ushort Type, uint Count, uint Value)>
        {
            (256, 4, 1, (uint)w), (257, 4, 1, (uint)h), (258, 3, 1, 1),
            (259, 3, 1, k < 0 ? 4u : 3u), (262, 3, 1, blackIs1 ? 1u : 0u),
            (273, 4, 1, 0), (277, 3, 1, 1), (278, 4, 1, (uint)h), (279, 4, 1, (uint)data.Length),
        };
        if (k > 0) tags.Add((292, 4, 1, 1u));   // T4 2-D
        tags.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        uint dataOffset = (uint)(8 + 2 + tags.Count * 12 + 4);
        bw.Write((ushort)tags.Count);
        foreach (var t in tags)
        {
            bw.Write(t.Tag); bw.Write(t.Type); bw.Write(t.Count);
            uint v = t.Tag == 273 ? dataOffset : t.Value;
            if (t.Type == 3) { bw.Write((ushort)v); bw.Write((ushort)0); } else bw.Write(v);
        }
        bw.Write(0u);
        bw.Write(data);
        return ms.ToArray();
    }
}

public static class Png
{
    /// <summary>PNG from raw samples (1/2/4/8-bit gray, 8-bit RGB, CMYK converted to RGB, or indexed with a palette).</summary>
    public static byte[] Encode(byte[] samples, int w, int h, int bpc, int comps, byte[]? palette, bool invert)
    {
        int colorType = palette != null ? 3 : comps >= 3 ? 2 : 0;
        int outComps = colorType == 2 ? 3 : 1;
        int depth = colorType == 2 ? 8 : bpc;
        if (comps == 4 && bpc != 8) { depth = 8; }
        int inRow = (w * comps * bpc + 7) / 8;
        int outRow = (w * outComps * depth + 7) / 8;
        var raw = new byte[(outRow + 1) * h];
        for (int y = 0; y < h; y++)
        {
            int o = y * (outRow + 1); raw[o] = 0;
            int i = y * inRow;
            if (i >= samples.Length) break;
            if (comps == 4)
            {
                for (int x = 0; x < w; x++)
                {
                    int p = i + x * 4; if (p + 3 >= samples.Length) break;
                    int kk = samples[p + 3];
                    raw[o + 1 + x * 3] = (byte)(255 - Math.Min(255, samples[p] + kk));
                    raw[o + 2 + x * 3] = (byte)(255 - Math.Min(255, samples[p + 1] + kk));
                    raw[o + 3 + x * 3] = (byte)(255 - Math.Min(255, samples[p + 2] + kk));
                }
            }
            else
            {
                int n = Math.Min(outRow, samples.Length - i);
                Array.Copy(samples, i, raw, o + 1, n);
                if (invert) for (int k = 0; k < n; k++) raw[o + 1 + k] = (byte)~raw[o + 1 + k];
            }
        }
        var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = (byte)depth; ihdr[9] = (byte)colorType;
        Chunk(ms, "IHDR", ihdr);
        if (palette != null) Chunk(ms, "PLTE", palette.Length % 3 == 0 ? palette : palette.Take(palette.Length / 3 * 3).ToArray());
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true)) zs.Write(raw, 0, raw.Length);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t); s.Write(data);
        uint crc = Crc(t, 0xFFFFFFFF); crc = Crc(data, crc) ^ 0xFFFFFFFF;
        var c = new byte[4]; BE(c, 0, crc); s.Write(c);
    }

    private static uint[]? _table;
    private static uint Crc(byte[] d, uint crc)
    {
        _table ??= Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
        foreach (var b in d) crc = _table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
