using System.IO.Compression;

namespace ThaiBraille.Core.Graphics;

/// <summary>An 8-bit grey picture: 0 = black, 255 = white. Transparent pixels count as white (paper).</summary>
public sealed class GrayImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public GrayImage(int width, int height, byte[]? pixels = null)
    {
        if (width < 1 || height < 1 || (long)width * height > 64_000_000) throw new ArgumentException("ขนาดภาพไม่ถูกต้อง");
        Width = width; Height = height;
        Pixels = pixels ?? Enumerable.Repeat((byte)255, width * height).ToArray();
        if (Pixels.Length != width * height) throw new ArgumentException("pixels");
    }

    public byte this[int x, int y]
    {
        get => Pixels[y * Width + x];
        set => Pixels[y * Width + x] = value;
    }

    /// <summary>Reads PNG (any colour type, 8 or 16 bits, interlaced too), BMP (1/4/8/24/32 bit, uncompressed)
    /// or PGM/PBM. Other formats (JPEG, GIF, TIFF) are converted to PNG by the Windows programs first.</summary>
    public static GrayImage Load(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length > 8 && data[0] == 0x89 && data[1] == (byte)'P' && data[2] == (byte)'N' && data[3] == (byte)'G') return Png.Decode(data);
        if (data.Length > 2 && data[0] == (byte)'B' && data[1] == (byte)'M') return Bmp.Decode(data);
        if (data.Length > 2 && data[0] == (byte)'P' && data[1] is (byte)'1' or (byte)'2' or (byte)'4' or (byte)'5') return Pnm.Decode(data);
        throw new NotSupportedException("รองรับภาพ PNG, BMP และ PGM (ภาพชนิดอื่นให้เปิดผ่านเครื่องมือภาพนูนใน Thai Braille Studio ซึ่งแปลงให้เอง)");
    }

    /// <summary>Saves as an 8-bit grey PNG (for previews).</summary>
    public void SavePng(string path) => File.WriteAllBytes(path, Png.Encode(this));

    public static byte Luma(int r, int g, int b) => (byte)Math.Clamp((r * 299 + g * 587 + b * 114 + 500) / 1000, 0, 255);

    /// <summary>A colour over white paper with alpha (0 = transparent).</summary>
    public static byte OverWhite(byte grey, int alpha) => (byte)((grey * alpha + 255 * (255 - alpha) + 127) / 255);
}

internal static class Png
{
    public static GrayImage Decode(byte[] d)
    {
        int pos = 8, w = 0, h = 0, depth = 0, type = 0, interlace = 0;
        byte[]? palette = null, palAlpha = null;
        var idat = new MemoryStream();
        while (pos + 8 <= d.Length)
        {
            int len = BE(d, pos); string kind = System.Text.Encoding.ASCII.GetString(d, pos + 4, 4);
            int s = pos + 8;
            if (len < 0 || s + len > d.Length) throw new InvalidDataException("PNG เสียหาย");
            switch (kind)
            {
                case "IHDR": w = BE(d, s); h = BE(d, s + 4); depth = d[s + 8]; type = d[s + 9]; interlace = d[s + 12]; break;
                case "PLTE": palette = d[s..(s + len)]; break;
                case "tRNS": palAlpha = d[s..(s + len)]; break;
                case "IDAT": idat.Write(d, s, len); break;
            }
            pos = s + len + 4;
            if (kind == "IEND") break;
        }
        if (w <= 0 || h <= 0) throw new InvalidDataException("PNG ไม่มีส่วนหัว");
        int channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException("PNG colour type " + type) };
        int bpp = Math.Max(1, channels * depth / 8);   // bytes per pixel for filtering
        idat.Position = 0;
        byte[] raw;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) { var o = new MemoryStream(); z.CopyTo(o); raw = o.ToArray(); }

        var img = new GrayImage(w, h);
        int rp = 0;
        // Adam7 passes (start x, start y, step x, step y); one pass covering everything when not interlaced
        var passes = interlace == 1
            ? new[] { (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2) }
            : new[] { (0, 0, 1, 1) };
        foreach (var (x0, y0, dx, dy) in passes)
        {
            int pw = (w - x0 + dx - 1) / dx, ph = (h - y0 + dy - 1) / dy;
            if (pw <= 0 || ph <= 0) continue;
            int stride = (pw * channels * depth + 7) / 8;
            var prev = new byte[stride];
            var cur = new byte[stride];
            for (int y = 0; y < ph; y++)
            {
                if (rp + 1 + stride > raw.Length) throw new InvalidDataException("PNG ข้อมูลไม่ครบ");
                int f = raw[rp++];
                Array.Copy(raw, rp, cur, 0, stride); rp += stride;
                Unfilter(f, cur, prev, bpp);
                for (int x = 0; x < pw; x++)
                    img[x0 + x * dx, y0 + y * dy] = Pixel(cur, x, type, depth, channels, palette, palAlpha);
                (prev, cur) = (cur, prev);
            }
        }
        return img;
    }

    private static byte Pixel(byte[] row, int x, int type, int depth, int channels, byte[]? pal, byte[]? palAlpha)
    {
        int Sample(int i)
        {
            if (depth == 8) return row[x * channels + i];
            if (depth == 16) return row[(x * channels + i) * 2];
            int bitPos = (x * channels + i) * depth;
            int v = (row[bitPos >> 3] >> (8 - depth - (bitPos & 7))) & ((1 << depth) - 1);
            return type == 3 ? v : v * 255 / ((1 << depth) - 1);
        }
        switch (type)
        {
            case 0: return (byte)Sample(0);
            case 2: return GrayImage.Luma(Sample(0), Sample(1), Sample(2));
            case 3:
            {
                int i = Sample(0);
                if (pal is null || i * 3 + 2 >= pal.Length) return 255;
                var g = GrayImage.Luma(pal[i * 3], pal[i * 3 + 1], pal[i * 3 + 2]);
                return palAlpha is not null && i < palAlpha.Length ? GrayImage.OverWhite(g, palAlpha[i]) : g;
            }
            case 4: return GrayImage.OverWhite((byte)Sample(0), Sample(1));
            default: return GrayImage.OverWhite(GrayImage.Luma(Sample(0), Sample(1), Sample(2)), Sample(3));
        }
    }

    private static void Unfilter(int f, byte[] cur, byte[] prev, int bpp)
    {
        for (int i = 0; i < cur.Length; i++)
        {
            int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
            cur[i] = f switch
            {
                0 => cur[i],
                1 => (byte)(cur[i] + a),
                2 => (byte)(cur[i] + b),
                3 => (byte)(cur[i] + (a + b) / 2),
                4 => (byte)(cur[i] + Paeth(a, b, c)),
                _ => throw new InvalidDataException("PNG filter " + f),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static int BE(byte[] d, int i) => (d[i] << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3];

    public static byte[] Encode(GrayImage img)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < img.Height; y++) { raw.WriteByte(0); raw.Write(img.Pixels, y * img.Width, img.Width); }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) { raw.Position = 0; raw.CopyTo(zs); }
        var o = new MemoryStream();
        o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        WBE(ihdr, 0, img.Width); WBE(ihdr, 4, img.Height); ihdr[8] = 8; ihdr[9] = 0;
        Chunk(o, "IHDR", ihdr); Chunk(o, "IDAT", z.ToArray()); Chunk(o, "IEND", Array.Empty<byte>());
        return o.ToArray();
    }

    private static void Chunk(Stream o, string kind, byte[] data)
    {
        var len = new byte[4]; WBE(len, 0, data.Length); o.Write(len);
        var body = System.Text.Encoding.ASCII.GetBytes(kind).Concat(data).ToArray();
        o.Write(body);
        var crc = new byte[4]; WBE(crc, 0, (int)Crc(body)); o.Write(crc);
    }

    private static void WBE(byte[] b, int i, int v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }

    private static uint[]? _crc;
    private static uint Crc(byte[] b)
    {
        _crc ??= Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
        uint r = 0xFFFFFFFF;
        foreach (var x in b) r = _crc[(r ^ x) & 0xFF] ^ (r >> 8);
        return r ^ 0xFFFFFFFF;
    }
}

internal static class Bmp
{
    public static GrayImage Decode(byte[] d)
    {
        int off = BitConverter.ToInt32(d, 10), hdr = BitConverter.ToInt32(d, 14);
        int w = BitConverter.ToInt32(d, 18), hRaw = BitConverter.ToInt32(d, 22);
        int bpp = BitConverter.ToInt16(d, 28), comp = hdr >= 40 ? BitConverter.ToInt32(d, 30) : 0;
        if (comp != 0 && comp != 3) throw new NotSupportedException("BMP แบบบีบอัดยังไม่รองรับ");
        int h = Math.Abs(hRaw);
        bool bottomUp = hRaw > 0;
        int colours = hdr >= 40 ? BitConverter.ToInt32(d, 46) : 0;
        if (colours == 0 && bpp <= 8) colours = 1 << bpp;
        int palAt = 14 + hdr;
        int stride = ((w * bpp + 31) / 32) * 4;
        var img = new GrayImage(w, h);
        for (int y = 0; y < h; y++)
        {
            int row = off + (bottomUp ? h - 1 - y : y) * stride;
            for (int x = 0; x < w; x++)
            {
                byte g;
                if (bpp >= 24) { int p = row + x * (bpp / 8); g = GrayImage.Luma(d[p + 2], d[p + 1], d[p]); if (bpp == 32 && comp == 0 && hdr >= 108) g = GrayImage.OverWhite(g, d[p + 3]); }
                else
                {
                    int bit = x * bpp, idx = (d[row + (bit >> 3)] >> (8 - bpp - (bit & 7))) & ((1 << bpp) - 1);
                    int p = palAt + idx * 4;
                    g = idx < colours && p + 2 < d.Length ? GrayImage.Luma(d[p + 2], d[p + 1], d[p]) : (byte)0;
                }
                img[x, y] = g;
            }
        }
        return img;
    }
}

internal static class Pnm
{
    public static GrayImage Decode(byte[] d)
    {
        int pos = 2;
        string Token()
        {
            while (pos < d.Length && (char.IsWhiteSpace((char)d[pos]) || d[pos] == '#'))
            {
                if (d[pos] == '#') while (pos < d.Length && d[pos] != '\n') pos++;
                else pos++;
            }
            int s = pos;
            while (pos < d.Length && !char.IsWhiteSpace((char)d[pos])) pos++;
            return System.Text.Encoding.ASCII.GetString(d, s, pos - s);
        }
        char kind = (char)d[1];
        int w = int.Parse(Token()), h = int.Parse(Token());
        int max = kind is '1' or '4' ? 1 : int.Parse(Token());
        pos++;
        var img = new GrayImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int v = kind switch
                {
                    '5' => d[pos + y * w + x] * 255 / max,
                    '2' => int.Parse(Token()) * 255 / max,
                    '1' => Token() == "1" ? 0 : 255,
                    _ => ((d[pos + y * ((w + 7) / 8) + x / 8] >> (7 - x % 8)) & 1) == 1 ? 0 : 255,
                };
                img[x, y] = (byte)v;
            }
        return img;
    }
}
