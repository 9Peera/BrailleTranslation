#nullable disable
// Braille embosser models (all Index Braille generations) and the job data sent to them.
// Layout values follow the embosser makers' published paper forms (cells × lines per paper size);
// the ESC D layout command is the documented Index V3/V4/V5 format.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ThaiBraille.WordAddin.Logic
{
    public sealed class EmbosserPaper
    {
        public string Id, Name;
        public double WidthMm, HeightMm;
        public int Cells, Lines;
        public EmbosserPaper(string id, string name, double w, double h, int cells, int lines)
        { Id = id; Name = name; WidthMm = w; HeightMm = h; Cells = cells; Lines = lines; }
        public override string ToString() { return string.Format("{0} — {1} ช่อง × {2} บรรทัด", Name, Cells, Lines); }
    }

    public sealed class EmbosserModel
    {
        public string Id, Name;
        /// <summary>5 / 4 / 3: layout sent with ESC D; 2 and 0: set on the embosser's panel, BRF only.</summary>
        public int Generation;
        public int MaxCells, MaxLines;
        public bool Duplex;
        public EmbosserPaper[] Papers;
        public bool SendsLayout { get { return Generation >= 3; } }
        public override string ToString() { return Name; }
    }

    public static class Embossers
    {
        private const double In = 25.4;

        private static readonly EmbosserPaper[] Tractor =
        {
            new EmbosserPaper("11.5x11", "กระดาษต่อเนื่อง 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("11.5x12", "กระดาษต่อเนื่อง 11.5 × 12 นิ้ว", 11.5 * In, 12 * In, 40, 28),
            new EmbosserPaper("8.5x11", "กระดาษต่อเนื่อง 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
            new EmbosserPaper("8.5x12", "กระดาษต่อเนื่อง 8.5 × 12 นิ้ว", 8.5 * In, 12 * In, 32, 28),
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 30, 27),
        };

        private static readonly EmbosserPaper[] Sheet =
        {
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 30, 27),
            new EmbosserPaper("a4-landscape", "A4 แนวนอน", 297, 210, 40, 18),
            new EmbosserPaper("letter", "Letter 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
            new EmbosserPaper("11.5x11", "แผ่น 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 40, 40),
            new EmbosserPaper("a5", "A5 (148 × 210 มม.)", 148, 210, 21, 18),
        };

        private static readonly EmbosserPaper[] Box =
        {
            new EmbosserPaper("11.5x11", "แผ่น 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("a4-landscape", "A4 แนวนอน (297 × 210 มม.)", 297, 210, 40, 18),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 47, 40),
        };

        private static readonly EmbosserPaper[] FourByFour =
        {
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 32, 27),
            new EmbosserPaper("letter", "Letter 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
        };

        private static readonly EmbosserPaper[] Generic = Tractor.Concat(Sheet.Where(p => p.Id != "a4")).ToArray();

        private static EmbosserModel M(string id, string name, int gen, int maxCells, int maxLines, bool duplex, EmbosserPaper[] papers)
        {
            return new EmbosserModel { Id = id, Name = name, Generation = gen, MaxCells = maxCells, MaxLines = maxLines, Duplex = duplex, Papers = papers };
        }

        public static readonly EmbosserModel[] All =
        {
            M("generic", "เครื่องอื่น / ส่ง BRF อย่างเดียว (ตั้งหน้าที่เครื่อง)", 0, 200, 200, false, Generic),
            M("index-basic-d-v5", "Index Basic-D V5", 5, 49, 41, true, Tractor),
            M("index-everest-d-v5", "Index Everest-D V5", 5, 48, 41, true, Sheet),
            M("index-braillebox-v5", "Index BrailleBox V5", 5, 48, 41, true, Box),
            M("index-fanfold-d-v5", "Index FanFold-D V5", 5, 49, 41, true, Tractor),
            M("index-basic-d-v4", "Index Basic-D V4", 4, 49, 41, true, Tractor),
            M("index-everest-d-v4", "Index Everest-D V4", 4, 48, 41, true, Sheet),
            M("index-braillebox-v4", "Index BrailleBox V4", 4, 48, 41, true, Box),
            M("index-basic-d-v3", "Index Basic-D V3", 3, 42, 30, true, Tractor),
            M("index-basic-s-v3", "Index Basic-S V3", 3, 42, 30, false, Tractor),
            M("index-everest-d-v3", "Index Everest-D V3", 3, 42, 41, true, Sheet),
            M("index-4x4-pro-v3", "Index 4X4 PRO V3", 3, 42, 30, true, FourByFour),
            M("index-4waves-pro-v3", "Index 4Waves PRO", 3, 42, 30, true, Tractor),
            M("index-basic-d-v2", "Index Basic-D V2", 2, 42, 30, true, Tractor),
            M("index-basic-s-v2", "Index Basic-S V2", 2, 42, 30, false, Tractor),
            M("index-everest-d-v2", "Index Everest-D V2", 2, 42, 41, true, Sheet),
            M("index-4x4-pro-v2", "Index 4X4 PRO V2", 2, 42, 30, true, FourByFour),
            M("index-basic-blue-bar", "Index Basic (Blue-Bar)", 0, 42, 30, false, Tractor),
        };

        public static EmbosserModel Find(string id)
        {
            return All.FirstOrDefault(m => m.Id == id) ?? All[0];
        }

        public static EmbosserPaper FindPaper(EmbosserModel m, string paperId)
        {
            return m.Papers.FirstOrDefault(p => p.Id == paperId) ?? m.Papers[0];
        }

        /// <summary>
        /// The ESC D layout command for Index V3/V4/V5 ("" for models set on their panel).
        /// V4/V5: braille table 0 (embosser default), 2.5 mm dots, 5 mm line spacing, page mode, copies, no embosser
        /// page numbers (the translator adds its own), characters per line, lines per page, margins 0.
        /// V3: same without CH/LP (V3 takes the line length from paper and margins set on the embosser).
        /// </summary>
        public static string LayoutCommand(EmbosserModel m, int cells, int lines, bool duplex, int copies)
        {
            if (!m.SendsLayout) return "";
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append('\u001b').Append('D');
            sb.Append("BT0,TD0,LS50,DP").Append(duplex && m.Duplex ? '2' : '1');
            if (copies > 1) sb.Append(",MC").Append(copies.ToString(ci));
            sb.Append(",PN0");
            if (m.Generation >= 4)
            {
                sb.Append(",CH").Append(cells.ToString(ci)).Append(",LP").Append(lines.ToString(ci)).Append(",BI0,TM0");
            }
            else
            {
                sb.Append(",IM").Append(m.Id == "index-4x4-pro-v3" ? "1" : "0").Append(",OM0,TM0,BM0");
            }
            sb.Append(';');
            return sb.ToString();
        }

        /// <summary>Bytes for one print job and how many times to send them (copies the embosser cannot count itself).</summary>
        public static (byte[] Data, int Sends) Job(EmbosserModel m, string brf, int cells, int lines, bool duplex, int copies)
        {
            copies = Math.Max(1, copies);
            Check(m, brf, cells, lines);
            var sb = new StringBuilder();
            sb.Append(LayoutCommand(m, cells, lines, duplex, copies));
            sb.Append(brf ?? "");
            if (m.SendsLayout) sb.Append('\u001a');   // end of document (Ctrl+Z), as Index V3–V5 expect
            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
            return (bytes, m.SendsLayout ? 1 : copies);
        }

        /// <summary>Refuses layouts the embosser cannot emboss, before anything is sent.</summary>
        public static void Check(EmbosserModel m, string brf, int cells, int lines)
        {
            if (cells > m.MaxCells)
                throw new ArgumentException(string.Format("{0} พิมพ์ได้สูงสุด {1} ช่องต่อบรรทัด แต่ตั้งไว้ {2} ช่อง", m.Name, m.MaxCells, cells));
            if (lines > m.MaxLines)
                throw new ArgumentException(string.Format("{0} พิมพ์ได้สูงสุด {1} บรรทัดต่อหน้า แต่ตั้งไว้ {2} บรรทัด", m.Name, m.MaxLines, lines));
            if (brf == null) return;
            foreach (var line in brf.Split('\n'))
            {
                var l = line.TrimEnd('\r', '\f');
                if (l.Length > cells && cells > 0)
                    throw new ArgumentException(string.Format("มีบรรทัดยาว {0} ช่อง เกินที่ตั้งไว้ {1} ช่อง — แปลใหม่ด้วยขนาดหน้านี้", l.Length, cells));
            }
        }
    }
}
