namespace ThaiBraille.Core.Graphics;

/// <summary>A raised dot on the page, in millimetres from the top-left corner of the paper.</summary>
public readonly record struct PageDot(double X, double Y, bool Braille);

/// <summary>
/// A high-resolution tactile page for an embosser driven through its Windows printer driver (Index Everest,
/// Basic-D, 4X4 PRO, FanFold-D, BrailleBox): graphic dots at the graphics pitch plus braille labels at standard
/// braille spacing. The Windows program draws each dot as a small black circle; the driver turns black into dots.
/// </summary>
public sealed class TactilePage
{
    public double WidthMm { get; init; } = 210;
    public double HeightMm { get; init; } = 297;
    public double MarginMm { get; init; } = 12.7;
    /// <summary>Distance between graphic dots (Index graphics: about 2.0 mm; braille dots are 2.5 mm apart).</summary>
    public double PitchMm { get; init; } = 2.0;
    public List<PageDot> Dots { get; } = new();

    /// <summary>Braille dot spacing: 2.5 mm within a cell, cells 6.2 mm apart, lines 10 mm apart.</summary>
    public const double DotMm = 2.5, CellMm = 6.2, LineMm = 10.0;

    public double AreaWidth => WidthMm - 2 * MarginMm;
    public double AreaHeight => HeightMm - 2 * MarginMm;

    /// <summary>Braille cells (Unicode) as dots, top-left of the first cell at (x, y) mm; returns the next line's y.</summary>
    public double AddBraille(string cells, double x, double y)
    {
        double cx = x, cy = y;
        foreach (var ch in cells)
        {
            if (ch == '\n') { cx = x; cy += LineMm; continue; }
            if (ch < '⠀' || ch > '⣿') { cx += CellMm; continue; }
            int b = ch - 0x2800;
            if (cx + DotMm > WidthMm - MarginMm + 0.01) { cx = x; cy += LineMm; }
            (int bit, int col, int row)[] map = { (0x01, 0, 0), (0x02, 0, 1), (0x04, 0, 2), (0x08, 1, 0), (0x10, 1, 1), (0x20, 1, 2), (0x40, 0, 3), (0x80, 1, 3) };
            foreach (var (bit, col, row) in map)
                if ((b & bit) != 0) Dots.Add(new PageDot(cx + col * DotMm, cy + row * DotMm, true));
            cx += CellMm;
        }
        return cy + LineMm;
    }

    /// <summary>Places a dot grid with its top-left at (x, y) mm, one dot every <see cref="PitchMm"/>.</summary>
    public void AddGrid(DotGrid g, double x, double y)
    {
        for (int gy = 0; gy < g.Height; gy++)
            for (int gx = 0; gx < g.Width; gx++)
                if (g[gx, gy]) Dots.Add(new PageDot(x + gx * PitchMm, y + gy * PitchMm, false));
    }

    /// <summary>The number of graphic dots that fit across and down below <paramref name="topMm"/>.</summary>
    public (int W, int H) GridSize(double topMm) =>
        ((int)Math.Floor(AreaWidth / PitchMm) + 1, (int)Math.Floor((HeightMm - MarginMm - topMm) / PitchMm) + 1);

    /// <summary>
    /// A test page: frame, horizontal, vertical and slanted lines, a circle, a filled square, a dotted line and
    /// a 1 cm scale, with a braille title. Lets the user check the driver settings before embossing pictures.
    /// </summary>
    public static TactilePage Test(string titleCells, double widthMm = 210, double heightMm = 297, double pitchMm = 2.0)
    {
        var p = new TactilePage { WidthMm = widthMm, HeightMm = heightMm, PitchMm = pitchMm };
        double top = p.AddBraille(titleCells, p.MarginMm, p.MarginMm) + 2;
        var (w, h) = p.GridSize(top);
        var g = new DotGrid(w, h);
        void Line(double ax, double ay, double bx, double by, int step = 1)
        {
            int n = (int)Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
            for (int i = 0; i <= n; i += step) g[(int)Math.Round(ax + (bx - ax) * i / Math.Max(1, n)), (int)Math.Round(ay + (by - ay) * i / Math.Max(1, n))] = true;
        }
        Line(0, 0, w - 1, 0); Line(0, h - 1, w - 1, h - 1); Line(0, 0, 0, h - 1); Line(w - 1, 0, w - 1, h - 1);
        int q = w / 4;
        Line(3, 4, w - 4, 4);                         // horizontal
        Line(3, 7, w - 4, 7, 2);                      // dotted
        Line(3, 10, 3, h / 2);                        // vertical
        Line(6, 10, q * 2, h / 2);                    // slanted
        int cx = q * 3, cy = h / 4 + 5, r = Math.Min(q - 2, h / 6);
        for (int a = 0; a < 360; a += 2)
            g[(int)Math.Round(cx + r * Math.Cos(a * Math.PI / 180)), (int)Math.Round(cy + r * Math.Sin(a * Math.PI / 180))] = true;
        int s = Math.Max(4, r);                       // filled square
        for (int y = h / 2 + 4; y < h / 2 + 4 + s && y < h - 2; y++) for (int x = 4; x < 4 + s; x++) g[x, y] = true;
        // 1 cm scale: ticks every centimetre along the bottom
        int perCm = (int)Math.Round(10 / pitchMm), sy = h - 4;
        Line(q * 2, sy, Math.Min(w - 4, q * 2 + perCm * 5), sy);
        for (int k = 0; k <= 5 && q * 2 + k * perCm < w - 3; k++) Line(q * 2 + k * perCm, sy - 2, q * 2 + k * perCm, sy);
        p.AddGrid(g, p.MarginMm, top);
        return p;
    }
}
