using ThaiBraille.Core;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Graphics;
using ThaiBraille.Core.Segmentation;

/// <summary>Tactile graphics: image reading, filters, braille-cell graphics, high-resolution pages, [[ภาพนูน …]].</summary>
static class GraphicTests
{
    /// <summary>White picture with a filled black square and a 1-pixel line.</summary>
    static GrayImage Shapes()
    {
        var img = new GrayImage(120, 80);
        for (int y = 10; y < 50; y++) for (int x = 10; x < 50; x++) img[x, y] = 0;
        for (int x = 5; x < 115; x++) img[x, 70] = 20;
        return img;
    }

    public static void Run(T t, ThaiSegmenter seg)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tbs-graphic-tests");
        Directory.CreateDirectory(dir);

        t.Test("PNG: write, read back (grey, colour, palette, alpha are decoded by one reader)", () =>
        {
            var img = Shapes();
            var path = Path.Combine(dir, "shapes.png");
            img.SavePng(path);
            var back = GrayImage.Load(path);
            T.Eq(img.Width, back.Width); T.Eq(img.Height, back.Height);
            T.True(img.Pixels.SequenceEqual(back.Pixels), "same pixels");
            var pgm = Path.Combine(dir, "a.pgm");
            File.WriteAllText(pgm, "P2\n3 1\n255\n0 128 255\n");
            var g = GrayImage.Load(pgm);
            T.Eq((byte)0, g[0, 0]); T.Eq((byte)255, g[2, 0]);
            T.Throws(() => GrayImage.Load(pgm + ".none"));
        });

        t.Test("threshold from the picture (Otsu)", () =>
        {
            var o = TactileGraphic.Otsu(Shapes());
            T.True(o > 20 && o < 250, "threshold " + o);
        });

        t.Test("areas fill, lines outline, thin lines survive", () =>
        {
            var img = Shapes();
            var areas = TactileGraphic.ToDots(img, new TactileOptions { Mode = TactileMode.Areas, MinSpeck = 0 }, 40, 30);
            var lines = TactileGraphic.ToDots(img, new TactileOptions { Mode = TactileMode.Lines, MinSpeck = 0 }, 40, 30);
            T.True(areas.Count > lines.Count * 1.5, $"areas {areas.Count} > lines {lines.Count}");
            // the square's middle: raised in Areas, flat in Lines
            int cx = 8, cy = 8;
            T.True(areas[cx, cy] && !lines[cx, cy], "inside the square");
            // the 1-pixel line near the bottom is still there in both
            bool Bottom(DotGrid g) => Enumerable.Range(0, g.Height).Any(y => Enumerable.Range(0, g.Width).Count(x => g[x, y]) > g.Width * 8 / 10);
            T.True(Bottom(areas) && Bottom(lines), "thin line kept");
        });

        t.Test("invert, thicken and speck removal", () =>
        {
            var img = Shapes();
            var normal = TactileGraphic.ToDots(img, new TactileOptions { Mode = TactileMode.Lines, Crop = false }, 40, 30);
            var thick = TactileGraphic.ToDots(img, new TactileOptions { Mode = TactileMode.Lines, Crop = false, Thicken = 1 }, 40, 30);
            T.True(thick.Count > normal.Count, "thicker");
            var speck = new GrayImage(100, 100); speck[50, 50] = 0; speck[10, 10] = 0;
            for (int x = 0; x < 100; x++) speck[x, 90] = 0;
            var clean = TactileGraphic.ToDots(speck, new TactileOptions { Mode = TactileMode.Areas, Crop = false, MinSpeck = 3 }, 50, 50);
            T.True(!clean[25, 25] && !clean[5, 5], "specks removed");
            var inv = TactileGraphic.ToDots(new GrayImage(10, 10, Enumerable.Repeat((byte)0, 100).ToArray()), new TactileOptions { Invert = true, Mode = TactileMode.Areas }, 5, 5);
            T.Eq(0, inv.Count);
        });

        t.Test("braille-cell graphic: width, proportions, 6 and 8 dots", () =>
        {
            var img = Shapes();
            var six = TactileGraphic.ToCells(img, new TactileOptions(), 20, 20);
            T.True(six.Count > 0 && six.All(r => r.Length <= 20 && r.All(c => c >= '⠀' && c <= '⠿')), "6-dot cells");
            var eight = TactileGraphic.ToCells(img, new TactileOptions(), 20, 20, eightDot: true);
            T.True(eight.Any(r => r.Any(c => c > '⠿')), "8-dot uses dots 7/8");
            // 120×80 picture: on 6.2 × 10 mm cells, 20 cells wide → about 124 mm × 83 mm → about 8 lines
            T.True(six.Count >= 6 && six.Count <= 10, "lines " + six.Count);
        });

        t.Test("high-resolution page: dot pitch, braille label spacing, test page", () =>
        {
            var page = new TactilePage { PitchMm = 2.0 };
            double next = page.AddBraille("⠁⠃", 20, 20);
            T.Eq(30.0, next);
            T.True(page.Dots.Contains(new PageDot(20, 20, true)) && page.Dots.Contains(new PageDot(26.2, 20, true)) && page.Dots.Contains(new PageDot(26.2, 22.5, true)), "a=1, b=12 at 2.5/6.2 mm");
            var g = new DotGrid(3, 1); g[0, 0] = true; g[2, 0] = true;
            page.AddGrid(g, 10, 50);
            T.True(page.Dots.Contains(new PageDot(14, 50, false)), "2 mm pitch");
            var test = TactilePage.Test("⠞⠑⠎⠞");
            T.True(test.Dots.Count > 500 && test.Dots.All(d => d.X >= 0 && d.Y >= 0 && d.X <= 210 && d.Y <= 297), "test page inside A4");
        });

        t.Test("[[ภาพนูน ไฟล์ คำอธิบาย]]: caption, graphic rows, kept on one page", () =>
        {
            var png = Path.Combine(dir, "sq.png");
            Shapes().SavePng(png);
            var e = new BrailleEngine(new BrailleProfile { Table = "th-g1.utb", CellsPerLine = 30, LinesPerPage = 25, ParagraphIndent = 2, Format = FormatMode.Original }, seg);
            var text = string.Join("\n", Enumerable.Repeat("แมวกินปลาทูทุกวันที่บ้านของคุณยายในต่างจังหวัด", 9)) + $"\n[[ภาพนูน {png} สี่เหลี่ยม]]\nแมว";
            var doc = e.Translate(text).Document;
            var gl = doc.AllLines.Where(l => l.IsGraphic).ToList();
            T.True(gl.Count > 3, "graphic lines");
            T.Eq(1, doc.Pages.Count(p => p.Lines.Any(l => l.IsGraphic)));
            T.True(doc.Pages.Count >= 2, "moved to the next page");
            var quoted = new BrailleEngine(new BrailleProfile { Table = "th-g1.utb", CellsPerLine = 30, LinesPerPage = 25, Format = FormatMode.Original }, seg)
                .Translate($"[[ภาพนูน \"{png}\"]]").Document.AllLines.Count(l => l.IsGraphic);
            T.True(quoted > 3, "quoted path, no caption");
            T.Throws(() => e.Translate("[[ภาพนูน /no/such/file.png ภาพ]]"));
            var (o, rest) = TactileGraphic.ParseOptions("แบบ=พื้นที่ หนา=2 กลับสี เข้ม=100 แผนที่ประเทศไทย");
            T.Eq(TactileMode.Areas, o.Mode); T.Eq(2, o.Thicken); T.True(o.Invert, "invert"); T.Eq<int?>(100, o.Threshold);
            T.Eq("แผนที่ประเทศไทย", rest);
            T.Eq("แบบ=พื้นที่ เข้ม=100 หนา=2 กลับสี", TactileGraphic.FormatOptions(o));
            var filled = e.Translate($"[[ภาพนูน {png} แบบ=พื้นที่ สี่เหลี่ยม]]").Document.AllLines.Where(l => l.IsGraphic).Sum(l => l.ToString().Count(c => c == '⠿'));
            var outlined = e.Translate($"[[ภาพนูน {png} แบบ=เส้น สี่เหลี่ยม]]").Document.AllLines.Where(l => l.IsGraphic).Sum(l => l.ToString().Count(c => c == '⠿'));
            T.True(filled > outlined, $"areas fill ({filled} full cells) vs lines ({outlined})");
        });
    }
}
