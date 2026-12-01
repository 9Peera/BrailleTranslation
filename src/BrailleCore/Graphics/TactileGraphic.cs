namespace ThaiBraille.Core.Graphics;

/// <summary>How the picture becomes raised dots.</summary>
public enum TactileMode
{
    /// <summary>Lines stay lines; large dark areas become outlines (the usual choice for diagrams and maps).</summary>
    Auto,
    /// <summary>Only outlines and lines (a photo or a filled drawing becomes a line drawing).</summary>
    Lines,
    /// <summary>Dark areas are filled with dots (silhouettes, bar charts).</summary>
    Areas,
}

/// <summary>Options shared by braille-cell graphics and high-resolution embossing (like TactileView's filters).</summary>
public sealed record TactileOptions
{
    public TactileMode Mode { get; init; } = TactileMode.Auto;
    /// <summary>Grey level 0–255 below which a pixel is dark; null = chosen from the picture (Otsu).</summary>
    public int? Threshold { get; init; }
    /// <summary>Light lines on a dark background: swap dark and light first.</summary>
    public bool Invert { get; init; }
    /// <summary>Extra dots added around every line (0 = as drawn).</summary>
    public int Thicken { get; init; }
    /// <summary>Groups of fewer raised dots than this are removed (specks of noise).</summary>
    public int MinSpeck { get; init; } = 2;
    /// <summary>Cut away the white border around the picture.</summary>
    public bool Crop { get; init; } = true;

    // Layout in a document (not used when making the dots)
    /// <summary>Width in cells (null = the text area).</summary>
    public int? Cells { get; init; }
    /// <summary>Height in lines at most (null = a page).</summary>
    public int? Lines { get; init; }
    /// <summary>Centred across the line.</summary>
    public bool Center { get; init; }
    /// <summary>Starts on a new braille page.</summary>
    public bool NewPage { get; init; }
}

/// <summary>A grid of raised (true) and flat dots.</summary>
public sealed class DotGrid
{
    public int Width { get; }
    public int Height { get; }
    private readonly bool[] _d;
    public DotGrid(int w, int h) { Width = Math.Max(1, w); Height = Math.Max(1, h); _d = new bool[Width * Height]; }
    public bool this[int x, int y]
    {
        get => x >= 0 && y >= 0 && x < Width && y < Height && _d[y * Width + x];
        set { if (x >= 0 && y >= 0 && x < Width && y < Height) _d[y * Width + x] = value; }
    }
    public int Count => _d.Count(b => b);
    public double Coverage => (double)Count / _d.Length;

    public GrayImage ToImage(int scale = 4)
    {
        var img = new GrayImage(Width * scale, Height * scale);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (this[x, y])
                    for (int dy = scale / 4; dy < scale - scale / 4 || dy == 0 && scale < 4; dy++)
                        for (int dx = scale / 4; dx < scale - scale / 4 || dx == 0 && scale < 4; dx++)
                            img[x * scale + dx, y * scale + dy] = 0;
        return img;
    }
}

/// <summary>
/// Turns a picture into raised dots, the way TactileView prepares an image: black and white, line drawing,
/// line thickness, removing specks, fitting to the page. Two results: braille-cell graphics (any embosser, BRF)
/// and a dot grid at the embosser's graphics pitch (printed through the Windows driver, e.g. Index).
/// </summary>
public static class TactileGraphic
{
    /// <summary>
    /// Leading options of a [[ภาพนูน …]] marker: แบบ=เส้น|พื้นที่|อัตโนมัติ (mode=lines|areas|auto), เข้ม=n
    /// (threshold=n), หนา=n (thicken=n), กลับสี (invert), ลบจุด=n (speck=n); in the document: กว้าง=n ตัวอักษร
    /// (cells=n), สูง=n บรรทัด (lines=n), กลาง (center), หน้าใหม่ (newpage). Returns the options and the description after them.
    /// </summary>
    public static (TactileOptions Options, string Description) ParseOptions(string text)
    {
        var o = new TactileOptions();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 0)
        {
            var w = words[0];
            var kv = w.Split('=', 2);
            string k = kv[0].ToLowerInvariant(), v = kv.Length > 1 ? kv[1].ToLowerInvariant() : "";
            if (kv.Length == 1 && k is "กลับสี" or "invert") o = o with { Invert = true };
            else if (kv.Length == 2 && k is "แบบ" or "mode")
                o = o with
                {
                    Mode = v switch
                    {
                        "เส้น" or "ลายเส้น" or "lines" or "line" => TactileMode.Lines,
                        "พื้นที่" or "ทึบ" or "areas" or "area" => TactileMode.Areas,
                        "อัตโนมัติ" or "auto" => TactileMode.Auto,
                        _ => throw new ArgumentException($"[[ภาพนูน …]]: แบบ={v} ใช้ เส้น, พื้นที่ หรือ อัตโนมัติ"),
                    },
                };
            else if (kv.Length == 2 && k is "เข้ม" or "threshold" && int.TryParse(v, out var t)) o = o with { Threshold = Math.Clamp(t, 1, 254) };
            else if (kv.Length == 2 && k is "หนา" or "thicken" && int.TryParse(v, out var n)) o = o with { Thicken = Math.Clamp(n, 0, 5) };
            else if (kv.Length == 2 && k is "ลบจุด" or "speck" && int.TryParse(v, out var sp)) o = o with { MinSpeck = Math.Clamp(sp, 0, 50) };
            else if (kv.Length == 2 && k is "กว้าง" or "cells" && int.TryParse(v, out var wc)) o = o with { Cells = Math.Clamp(wc, 2, 200) };
            else if (kv.Length == 2 && k is "สูง" or "lines" && int.TryParse(v, out var hl)) o = o with { Lines = Math.Clamp(hl, 1, 200) };
            else if (kv.Length == 1 && k is "กลาง" or "center" or "centre") o = o with { Center = true };
            else if (kv.Length == 1 && k is "หน้าใหม่" or "newpage") o = o with { NewPage = true };
            else break;
            words.RemoveAt(0);
        }
        return (o, string.Join(" ", words));
    }

    /// <summary>The options as marker words (the inverse of <see cref="ParseOptions"/>; defaults left out).</summary>
    public static string FormatOptions(TactileOptions o)
    {
        var w = new List<string>();
        if (o.Mode != TactileMode.Auto) w.Add("แบบ=" + (o.Mode == TactileMode.Lines ? "เส้น" : "พื้นที่"));
        if (o.Threshold is int t) w.Add("เข้ม=" + t);
        if (o.Thicken > 0) w.Add("หนา=" + o.Thicken);
        if (o.Invert) w.Add("กลับสี");
        if (o.MinSpeck != 2) w.Add("ลบจุด=" + o.MinSpeck);
        if (o.Cells is int c) w.Add("กว้าง=" + c);
        if (o.Lines is int l) w.Add("สูง=" + l);
        if (o.Center) w.Add("กลาง");
        if (o.NewPage) w.Add("หน้าใหม่");
        return string.Join(" ", w);
    }

    /// <summary>Picture → dark (true) / light pixels after threshold and inversion.</summary>
    public static bool[,] Binarize(GrayImage img, TactileOptions o, out int threshold)
    {
        threshold = o.Threshold ?? Otsu(img);
        var b = new bool[img.Width, img.Height];
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
                b[x, y] = (img[x, y] < threshold) ^ o.Invert;
        return b;
    }

    /// <summary>Otsu's threshold, kept between 40 and 220 so a nearly white or black page still works.</summary>
    public static int Otsu(GrayImage img)
    {
        var hist = new long[256];
        foreach (var p in img.Pixels) hist[p]++;
        long total = img.Pixels.Length, sumAll = 0;
        for (int i = 0; i < 256; i++) sumAll += i * hist[i];
        long wB = 0, sumB = 0; double best = -1; int t = 128;
        for (int i = 0; i < 256; i++)
        {
            wB += hist[i]; if (wB == 0) continue;
            long wF = total - wB; if (wF == 0) break;
            sumB += i * hist[i];
            double mB = (double)sumB / wB, mF = (double)(sumAll - sumB) / wF;
            double between = (double)wB * wF * (mB - mF) * (mB - mF);
            if (between > best) { best = between; t = i + 1; }
        }
        return Math.Clamp(t, 40, 220);
    }

    /// <summary>The dots for a grid of <paramref name="w"/> × <paramref name="h"/> dots, each <paramref name="dotW"/> ×
    /// <paramref name="dotH"/> mm, keeping the picture's proportions (centred). Returns the grid and the size used.</summary>
    public static DotGrid ToDots(GrayImage img, TactileOptions o, int w, int h, double dotW = 1, double dotH = 1)
    {
        var dark = Binarize(img, o, out _);
        int x0 = 0, y0 = 0, x1 = img.Width - 1, y1 = img.Height - 1;
        if (o.Crop && !Bounds(dark, out x0, out y0, out x1, out y1)) return new DotGrid(w, h);
        int iw = x1 - x0 + 1, ih = y1 - y0 + 1;

        // Fit: the picture keeps its proportions on paper (dots may not be square).
        double scale = Math.Min(w * dotW / iw, h * dotH / ih);
        int gw = Math.Max(1, Math.Min(w, (int)Math.Round(iw * scale / dotW)));
        int gh = Math.Max(1, Math.Min(h, (int)Math.Round(ih * scale / dotH)));

        // Mode: in Auto, an area is "large" when it is wider than about two dots in both directions → outline it.
        bool lines = o.Mode == TactileMode.Lines;
        bool auto = o.Mode == TactileMode.Auto;
        double pxPerDot = Math.Max((double)iw / gw, (double)ih / gh);
        bool[,] src = dark;
        if (lines || auto)
        {
            int r = Math.Max(1, (int)Math.Round(pxPerDot * (lines ? 0.6 : 1.2)));
            src = Outline(dark, x0, y0, x1, y1, r, keepThin: true);
        }

        var g = new DotGrid(gw, gh);
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                int ax = x0 + (int)((long)gx * iw / gw), bx = x0 + (int)((long)(gx + 1) * iw / gw);
                int ay = y0 + (int)((long)gy * ih / gh), by = y0 + (int)((long)(gy + 1) * ih / gh);
                bx = Math.Max(bx, ax + 1); by = Math.Max(by, ay + 1);
                int n = 0, on = 0;
                for (int y = ay; y < by && y <= y1; y++)
                    for (int x = ax; x < bx && x <= x1; x++) { n++; if (src[x, y]) on++; }
                // A line thinner than a dot still raises the dots it crosses (on ≥ a third of the cell's side).
                g[gx, gy] = n > 0 && ((lines || auto ? on * 6 >= n : on * 2 >= n) || (on > 0 && on * 3 >= Math.Min(bx - ax, by - ay)));
            }
        for (int i = 0; i < o.Thicken; i++) g = Dilate(g);
        if (o.MinSpeck > 1) RemoveSpecks(g, o.MinSpeck);

        // Centre in the requested area.
        if (gw == w && gh == h) return g;
        var full = new DotGrid(w, h);
        int ox = (w - gw) / 2, oy = 0;
        for (int y = 0; y < gh; y++) for (int x = 0; x < gw; x++) full[x + ox, y + oy] = g[x, y];
        return full;
    }

    /// <summary>
    /// Braille-cell graphic: <paramref name="cells"/> × <paramref name="lines"/> cells, 2 × 3 dots each (2 × 4 with
    /// <paramref name="eightDot"/>). Proportions follow the standard cell (6.2 mm × 10 mm, dots 2.5 mm apart).
    /// Trailing blank lines are dropped; the result is one string of braille cells per line.
    /// </summary>
    public static List<string> ToCells(GrayImage img, TactileOptions o, int cells, int lines, bool eightDot = false)
    {
        int rows = eightDot ? 4 : 3;
        // Dot pitch inside a cell grid: 6.2 mm / 2 across, 10 mm / 3 (or 4) down.
        var grid = ToDots(img, o, cells * 2, lines * rows, 3.1, 10.0 / rows);
        var result = new List<string>();
        for (int l = 0; l < lines; l++)
        {
            var sb = new System.Text.StringBuilder(cells);
            for (int c = 0; c < cells; c++)
            {
                int bits = 0, x = c * 2, y = l * rows;
                if (grid[x, y]) bits |= 0x01;
                if (grid[x, y + 1]) bits |= 0x02;
                if (grid[x, y + 2]) bits |= 0x04;
                if (grid[x + 1, y]) bits |= 0x08;
                if (grid[x + 1, y + 1]) bits |= 0x10;
                if (grid[x + 1, y + 2]) bits |= 0x20;
                if (eightDot && grid[x, y + 3]) bits |= 0x40;
                if (eightDot && grid[x + 1, y + 3]) bits |= 0x80;
                sb.Append((char)(0x2800 + bits));
            }
            result.Add(sb.ToString().TrimEnd('⠀'));
        }
        while (result.Count > 0 && result[^1].Length == 0) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>Plain description for a reader who cannot see the preview.</summary>
    public static string Describe(DotGrid g, double pitchMm = 0)
    {
        int minX = g.Width, minY = g.Height, maxX = -1, maxY = -1;
        for (int y = 0; y < g.Height; y++) for (int x = 0; x < g.Width; x++)
            if (g[x, y]) { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
        if (maxX < 0) return "ไม่มีจุดนูนเลย: ลองลดความเข้ม (threshold) หรือเปลี่ยนเป็นแบบพื้นที่";
        string size = pitchMm > 0
            ? $"กว้าง {(maxX - minX + 1) * pitchMm / 10:0.#} ซม. สูง {(maxY - minY + 1) * pitchMm / 10:0.#} ซม."
            : $"กว้าง {maxX - minX + 1} จุด สูง {maxY - minY + 1} จุด";
        var pct = g.Coverage * 100;
        var density = pct > 45 ? " (จุดแน่นมาก อาจคลำยาก ลองแบบลายเส้น)" : pct < 1 ? " (จุดน้อยมาก ลองเพิ่มความหนาเส้น)" : "";
        return $"{size} จุดนูน {g.Count:N0} จุด {pct:0.#}% ของพื้นที่{density}";
    }

    // ------------------------------------------------------------------ pixel operations

    private static bool Bounds(bool[,] b, out int x0, out int y0, out int x1, out int y1)
    {
        int w = b.GetLength(0), h = b.GetLength(1);
        x0 = w; y0 = h; x1 = -1; y1 = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            if (b[x, y]) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) { x0 = y0 = 0; x1 = w - 1; y1 = h - 1; return false; }
        return true;
    }

    /// <summary>Keeps the edge band (width <paramref name="r"/>) of dark areas; thin parts (lines) stay whole.</summary>
    private static bool[,] Outline(bool[,] b, int x0, int y0, int x1, int y1, int r, bool keepThin)
    {
        int w = b.GetLength(0), h = b.GetLength(1);
        // Distance to the nearest light pixel, chessboard metric, two passes.
        var dist = new int[w, h];
        const int Inf = 1 << 20;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (!b[x, y]) { dist[x, y] = 0; continue; }
                int d = Inf;
                if (x > x0) d = Math.Min(d, dist[x - 1, y] + 1); else d = 1;
                if (y > y0) d = Math.Min(d, dist[x, y - 1] + 1); else d = 1;
                if (x > x0 && y > y0) d = Math.Min(d, dist[x - 1, y - 1] + 1);
                if (x < x1 && y > y0) d = Math.Min(d, dist[x + 1, y - 1] + 1);
                dist[x, y] = d;
            }
        for (int y = y1; y >= y0; y--)
            for (int x = x1; x >= x0; x--)
            {
                if (dist[x, y] == 0) continue;
                int d = dist[x, y];
                if (x < x1) d = Math.Min(d, dist[x + 1, y] + 1); else d = 1;
                if (y < y1) d = Math.Min(d, dist[x, y + 1] + 1); else d = 1;
                if (x < x1 && y < y1) d = Math.Min(d, dist[x + 1, y + 1] + 1);
                if (x > x0 && y < y1) d = Math.Min(d, dist[x - 1, y + 1] + 1);
                dist[x, y] = d;
            }
        var o = new bool[w, h];
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                o[x, y] = dist[x, y] > 0 && dist[x, y] <= r;
        return o;
    }

    private static DotGrid Dilate(DotGrid g)
    {
        var o = new DotGrid(g.Width, g.Height);
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                o[x, y] = g[x, y] || g[x - 1, y] || g[x + 1, y] || g[x, y - 1] || g[x, y + 1];
        return o;
    }

    private static void RemoveSpecks(DotGrid g, int min)
    {
        var seen = new bool[g.Width, g.Height];
        var stack = new Stack<(int, int)>();
        var group = new List<(int, int)>();
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
            {
                if (!g[x, y] || seen[x, y]) continue;
                group.Clear(); stack.Push((x, y)); seen[x, y] = true;
                while (stack.Count > 0)
                {
                    var (cx, cy) = stack.Pop(); group.Add((cx, cy));
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (g[nx, ny] && !seen[nx, ny]) { seen[nx, ny] = true; stack.Push((nx, ny)); }
                    }
                }
                if (group.Count < min) foreach (var (gx, gy) in group) g[gx, gy] = false;
            }
    }
}
