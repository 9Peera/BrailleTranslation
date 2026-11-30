using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;

namespace ThaiBraille.WordAddin
{
    /// <summary>
    /// Printing braille through an embosser's Windows driver (ViewPlus and others that emboss what is drawn black):
    /// each raised dot is a small black circle at standard braille spacing — dots 2.5 mm apart, cells 6.2 mm,
    /// lines 10 mm — so the driver embosses it as one dot. Also used for tactile graphics at their own pitch.
    /// </summary>
    public static class DriverPrinter
    {
        public const float DotMm = 2.5f, CellMm = 6.2f, LineMm = 10f, DiameterMm = 1.5f;

        /// <summary>Dots (x, y in mm from the paper's top-left corner) for one page of braille lines.</summary>
        public static List<PointF> BrailleDots(IList<string> lines, float leftMm, float topMm)
        {
            var dots = new List<PointF>();
            for (int l = 0; l < lines.Count; l++)
            {
                var row = lines[l] ?? "";
                for (int c = 0; c < row.Length; c++)
                {
                    int b = row[c] - 0x2800;
                    if (b <= 0 || b > 0xFF) continue;
                    float x = leftMm + c * CellMm, y = topMm + l * LineMm;
                    if ((b & 0x01) != 0) dots.Add(new PointF(x, y));
                    if ((b & 0x02) != 0) dots.Add(new PointF(x, y + DotMm));
                    if ((b & 0x04) != 0) dots.Add(new PointF(x, y + 2 * DotMm));
                    if ((b & 0x08) != 0) dots.Add(new PointF(x + DotMm, y));
                    if ((b & 0x10) != 0) dots.Add(new PointF(x + DotMm, y + DotMm));
                    if ((b & 0x20) != 0) dots.Add(new PointF(x + DotMm, y + 2 * DotMm));
                    if ((b & 0x40) != 0) dots.Add(new PointF(x, y + 3 * DotMm));
                    if ((b & 0x80) != 0) dots.Add(new PointF(x + DotMm, y + 3 * DotMm));
                }
            }
            return dots;
        }

        /// <summary>Prints pages of dots to <paramref name="printer"/> (one Windows print job), copies set in the driver.</summary>
        public static void Print(string printer, string title, IList<List<PointF>> pages, int copies = 1)
        {
            if (pages.Count == 0) return;
            using (var pd = new PrintDocument())
            {
                pd.PrinterSettings.PrinterName = printer;
                if (!pd.PrinterSettings.IsValid) throw new InvalidOperationException("ไม่พบเครื่องพิมพ์ \"" + printer + "\" ใน Windows");
                pd.PrinterSettings.Copies = (short)Math.Max(1, Math.Min(99, copies));
                pd.DocumentName = title;
                pd.OriginAtMargins = false;
                int page = 0;
                pd.PrintPage += (o, e) =>
                {
                    var g = e.Graphics;
                    g.PageUnit = GraphicsUnit.Millimeter;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float hx = e.PageSettings.HardMarginX * 0.254f, hy = e.PageSettings.HardMarginY * 0.254f;
                    const float r = DiameterMm / 2;
                    foreach (var d in pages[page]) g.FillEllipse(Brushes.Black, d.X - hx - r, d.Y - hy - r, 2 * r, 2 * r);
                    page++;
                    e.HasMorePages = page < pages.Count;
                };
                pd.Print();
            }
        }
    }
}
