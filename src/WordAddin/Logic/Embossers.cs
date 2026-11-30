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
        public double WidthMm, HeightMm;          // one page (for a booklet: half of the landscape sheet)
        public int Cells, Lines;                  // cells × lines that fit on the page
        public int Top, Bottom, Left, Right;      // default margins (lines / cells) for a well-centred text area
        public bool Booklet;                      // landscape sheet folded in half (saddle stitch)
        public EmbosserPaper(string id, string name, double w, double h, int cells, int lines, bool booklet = false)
        {
            Id = id; Name = name; WidthMm = w; HeightMm = h; Cells = cells; Lines = lines; Booklet = booklet;
            NiceMargins(w, h, cells, lines, booklet, out Top, out Bottom, out Left, out Right);
        }

        /// <summary>Default margins: the text area centred with about half an inch (12.7 mm) on every side — 10 mm on
        /// the small pages of a booklet, with one cell more on the binding side. Same rule as BrailleCore's PaperType.</summary>
        public static void NiceMargins(double w, double h, int cells, int lines, bool booklet, out int top, out int bottom, out int left, out int right)
        {
            double side = booklet ? 10 : 12.7;
            int tc = Math.Max(1, Math.Min(cells, (int)Math.Floor((w - 2 * side) / 6.2) - (booklet ? 1 : 0)));
            int tl = Math.Max(1, Math.Min(lines, (int)Math.Floor((h - 2 * side) / 10.0)));
            int ex = cells - tc, ey = lines - tl;
            left = (ex + 1) / 2; right = ex - left;
            if (booklet && right > 0) { left++; right--; }
            top = (ey + 1) / 2; bottom = ey - top;
        }
        public bool Landscape { get { return WidthMm > HeightMm; } }
        public int TextCells { get { return Cells - Left - Right; } }
        public int TextLines { get { return Lines - Top - Bottom; } }

        /// <summary>"A4 (210 × 297 มม.) — แนวตั้ง — 30 ตัวอักษร × 27 บรรทัด"</summary>
        public override string ToString()
        {
            var orientation = Booklet ? "บุ๊กเล็ต (แผ่นแนวนอน พับครึ่ง)" : Landscape ? "แนวนอน" : "แนวตั้ง";
            return string.Format("{0} — {1} — {2} ตัวอักษร × {3} บรรทัด", Name, orientation, TextCells, TextLines);
        }
    }

    public sealed class EmbosserModel
    {
        public string Id, Name;
        /// <summary>5 / 4 / 3: layout sent with ESC D; 2 and 0: set on the embosser's panel, BRF only.</summary>
        public bool Booklet { get { return Papers.Any(p => p.Booklet); } }
        public int Generation;
        public int MaxCells, MaxLines;
        public bool Duplex;
        public EmbosserPaper[] Papers;
        public bool SendsLayout { get { return Generation >= 3 && Protocol == "index"; } }
        /// <summary>How a job reaches the embosser: "index" (BRF + Index ESC D layout), "panel" (BRF as text; page size
        /// set on the embosser's panel), "driver" (braille drawn as dots through the Windows printer driver, e.g. ViewPlus).</summary>
        public string Protocol = "index";
        /// <summary>Maker, for grouping the list in settings.</summary>
        public string Maker = "Index Braille";
        public bool ThroughDriver { get { return Protocol == "driver"; } }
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
            new EmbosserPaper("a4-landscape", "A4 (297 × 210 มม.)", 297, 210, 40, 18),
            new EmbosserPaper("letter", "Letter 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
            new EmbosserPaper("11.5x11", "กระดาษแผ่น 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 40, 40),
            new EmbosserPaper("a5", "A5 (148 × 210 มม.)", 148, 210, 21, 18),
            new EmbosserPaper("a4-booklet", "A4 พับครึ่ง (หน้าละ 148 × 210 มม.)", 148.5, 210, 21, 18, booklet: true),
            new EmbosserPaper("a3-booklet", "A3 พับครึ่ง (หน้าละ 210 × 297 มม.)", 210, 297, 28, 27, booklet: true),
            new EmbosserPaper("tabloid-booklet", "11 × 17 นิ้ว พับครึ่ง (หน้าละ 8.5 × 11 นิ้ว)", 8.5 * In, 11 * In, 29, 25, booklet: true),
            new EmbosserPaper("letter-booklet", "Letter พับครึ่ง (หน้าละ 5.5 × 8.5 นิ้ว)", 5.5 * In, 8.5 * In, 19, 18, booklet: true),
        };

        private static readonly EmbosserPaper[] Box =
        {
            new EmbosserPaper("11.5x11", "กระดาษแผ่น 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("a4-landscape", "A4 (297 × 210 มม.)", 297, 210, 40, 18),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 47, 40),
            new EmbosserPaper("a3-booklet", "A3 พับครึ่ง (หน้าละ 210 × 297 มม.)", 210, 297, 28, 27, booklet: true),
            new EmbosserPaper("tabloid-booklet", "11 × 17 นิ้ว พับครึ่ง (หน้าละ 8.5 × 11 นิ้ว)", 8.5 * In, 11 * In, 29, 25, booklet: true),
            new EmbosserPaper("a4-booklet", "A4 พับครึ่ง (หน้าละ 148 × 210 มม.)", 148.5, 210, 21, 18, booklet: true),
        };

        private static readonly EmbosserPaper[] FourByFour =
        {
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 32, 27),
            new EmbosserPaper("letter", "Letter 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
        };

        /// <summary>
        /// Paper types for a braille file (BRF/PEF), the same table as BrailleProfile.Papers in the translator:
        /// cells × lines that fit (6.2 mm cells, 10 mm lines) and margins that centre the text. Ids are AddinSettings.Papers.
        /// </summary>
        public static readonly EmbosserPaper[] FilePapers =
        {
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 32, 28),
            new EmbosserPaper("a4-landscape", "A4 (297 × 210 มม.)", 297, 210, 46, 19),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 46, 41),
            new EmbosserPaper("a3-landscape", "A3 (420 × 297 มม.)", 420, 297, 66, 28),
            new EmbosserPaper("letter", "Letter (8.5 × 11 นิ้ว)", 8.5 * In, 11 * In, 33, 26),
            new EmbosserPaper("letter-landscape", "Letter (11 × 8.5 นิ้ว)", 11 * In, 8.5 * In, 43, 20),
            new EmbosserPaper("braille-11x11.5", "กระดาษอักษรเบรลล์ 11 × 11.5 นิ้ว", 11 * In, 11.5 * In, 43, 27),
            new EmbosserPaper("braille-11.5x11", "กระดาษอักษรเบรลล์ 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 45, 26),
            new EmbosserPaper("tractor-11x8.5", "กระดาษต่อเนื่อง 11 × 8.5 นิ้ว", 11 * In, 8.5 * In, 43, 20),
            new EmbosserPaper("a4-booklet", "A4 (แผ่น 297 × 210 มม. หน้าละ 148 × 210 มม.)", 148.5, 210, 23, 19, true),
            new EmbosserPaper("a3-booklet", "A3 (แผ่น 420 × 297 มม. หน้าละ 210 × 297 มม.)", 210, 297, 33, 29, true),
            new EmbosserPaper("letter-booklet", "Letter (แผ่น 11 × 8.5 นิ้ว หน้าละ 5.5 × 8.5 นิ้ว)", 5.5 * In, 8.5 * In, 21, 19, true),
            new EmbosserPaper("tabloid-booklet", "11 × 17 นิ้ว (หน้าละ 8.5 × 11 นิ้ว)", 8.5 * In, 11 * In, 33, 26, true),
            new EmbosserPaper("braille-booklet", "กระดาษอักษรเบรลล์ (แผ่น 11.5 × 11 นิ้ว หน้าละ 5.75 × 11 นิ้ว)", 146, 11 * In, 22, 26, true),
        };

        private static EmbosserModel M(string id, string name, int gen, int maxCells, int maxLines, bool duplex, EmbosserPaper[] papers)
        {
            return new EmbosserModel { Id = id, Name = name, Generation = gen, MaxCells = maxCells, MaxLines = maxLines, Duplex = duplex, Papers = papers };
        }

        /// <summary>An embosser that takes BRF as text, with its page size set on its own panel.</summary>
        private static EmbosserModel Panel(string maker, string id, string name, int maxCells, int maxLines, bool duplex, EmbosserPaper[] papers)
        {
            return new EmbosserModel { Id = id, Name = name, Generation = 0, MaxCells = maxCells, MaxLines = maxLines, Duplex = duplex, Papers = papers, Protocol = "panel", Maker = maker };
        }

        /// <summary>An embosser printed through its Windows driver (braille drawn as dots, the driver embosses black).</summary>
        private static EmbosserModel Driver(string maker, string id, string name, bool duplex, EmbosserPaper[] papers)
        {
            return new EmbosserModel { Id = id, Name = name, Generation = 0, MaxCells = 80, MaxLines = 60, Duplex = duplex, Papers = papers, Protocol = "driver", Maker = maker };
        }

        /// <summary>Tractor and sheet papers together (embossers that take both).</summary>
        private static readonly EmbosserPaper[] AnyPaper = Tractor.Concat(Sheet.Where(p => !p.Booklet)).GroupBy(p => p.Id).Select(g => g.First()).ToArray();

        private static readonly EmbosserPaper[] SheetOnly = Sheet.Where(p => !p.Booklet).ToArray();

        /// <summary>Sheet papers a Windows-driver embosser prints on (the driver sets the paper).</summary>
        private static readonly EmbosserPaper[] DriverPaper =
        {
            new EmbosserPaper("letter", "Letter 8.5 × 11 นิ้ว", 8.5 * In, 11 * In, 32, 25),
            new EmbosserPaper("a4", "A4 (210 × 297 มม.)", 210, 297, 30, 27),
            new EmbosserPaper("11.5x11", "กระดาษอักษรเบรลล์ 11.5 × 11 นิ้ว", 11.5 * In, 11 * In, 40, 25),
            new EmbosserPaper("11x11.5", "กระดาษอักษรเบรลล์ 11 × 11.5 นิ้ว", 11 * In, 11.5 * In, 40, 26),
            new EmbosserPaper("legal", "Legal 8.5 × 14 นิ้ว", 8.5 * In, 14 * In, 32, 32),
            new EmbosserPaper("tabloid", "11 × 17 นิ้ว", 11 * In, 17 * In, 40, 40),
            new EmbosserPaper("a3", "A3 (297 × 420 มม.)", 297, 420, 44, 40),
        };

        public static readonly EmbosserModel[] All =
        {
            M("generic", "ส่งออกเป็นไฟล์อักษรเบรลล์", 0, 200, 200, false, FilePapers),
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

            // Braillo (Norway): production embossers, page size set on the embosser
            Panel("Braillo", "braillo-200", "Braillo 200", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-270", "Braillo 270", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-300-s2", "Braillo 300 S2", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-400-s", "Braillo 400 S", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-400-sr", "Braillo 400 SR", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-440-sw", "Braillo 440 SW / SWSF", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-650-sf", "Braillo 650 SF / PE", 42, 40, true, Tractor),
            Panel("Braillo", "braillo-other", "Braillo (รุ่นอื่น)", 42, 40, true, Tractor),

            // Enabling Technologies (USA)
            Panel("Enabling Technologies", "et-romeo-60", "Enabling Technologies Romeo 60", 44, 40, false, AnyPaper),
            Panel("Enabling Technologies", "et-romeo-attache", "Enabling Technologies Romeo Attaché / Attaché Pro", 44, 40, false, SheetOnly),
            Panel("Enabling Technologies", "et-juliet-120", "Enabling Technologies Juliet 120", 44, 40, true, AnyPaper),
            Panel("Enabling Technologies", "et-juliet-classic", "Enabling Technologies Juliet Classic / Pro 60", 44, 40, true, AnyPaper),
            Panel("Enabling Technologies", "et-trident", "Enabling Technologies Trident", 44, 40, true, AnyPaper),
            Panel("Enabling Technologies", "et-bookmaker", "Enabling Technologies BookMaker", 44, 40, true, SheetOnly),
            Panel("Enabling Technologies", "et-thomas", "Enabling Technologies Thomas / Thomas Pro", 44, 40, false, AnyPaper),
            Panel("Enabling Technologies", "et-marathon", "Enabling Technologies Marathon", 44, 40, true, AnyPaper),
            Panel("Enabling Technologies", "et-phoenix", "Enabling Technologies Phoenix Gold / Silver", 44, 40, true, AnyPaper),

            // ViewPlus (USA): printed through the Windows driver; the driver sets paper and two-sided printing
            Driver("ViewPlus", "viewplus-columbia", "ViewPlus Columbia", true, DriverPaper),
            Driver("ViewPlus", "viewplus-delta", "ViewPlus Delta", true, DriverPaper),
            Driver("ViewPlus", "viewplus-elite", "ViewPlus Elite 150 / 200", true, DriverPaper),
            Driver("ViewPlus", "viewplus-premier", "ViewPlus Premier 80 / 100", false, DriverPaper),
            Driver("ViewPlus", "viewplus-max", "ViewPlus Max / Pro Gen II", false, DriverPaper),
            Driver("ViewPlus", "viewplus-spotdot", "ViewPlus SpotDot (สีและอักษรเบรลล์)", true, DriverPaper),
            Driver("ViewPlus", "viewplus-emfuse", "ViewPlus EmFuse (สีและอักษรเบรลล์)", true, DriverPaper),
            Driver("ViewPlus", "viewplus-emprint", "ViewPlus EmPrint", false, DriverPaper),

            // others that take BRF as text
            Panel("Harpo", "harpo-mountbatten", "Harpo Mountbatten Brailler", 42, 40, false, SheetOnly),
            Panel("Nippon Telesoft", "nippon-esa721", "Nippon Telesoft ESA721 / ESA600G", 42, 40, true, AnyPaper),
            Panel("Thiel", "thiel-impacto", "Thiel Impacto / Beta-X3", 42, 40, true, Tractor),
            Panel("อื่นๆ", "other-brf", "เครื่องพิมพ์อักษรเบรลล์อื่นที่รับไฟล์ BRF (ตั้งขนาดหน้าที่เครื่อง)", 60, 60, true, AnyPaper),
            Driver("อื่นๆ", "other-driver", "เครื่องพิมพ์อักษรเบรลล์อื่นที่พิมพ์ผ่านไดรเวอร์ Windows (วาดจุด)", true, DriverPaper),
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
        /// Booklet paper: the print type (booklet / saddle stitch) is left to the embosser's panel setting, since Index
        /// does not publish its ESC D code; a binding margin of one cell is sent (Index requires one for booklets).
        public static string LayoutCommand(EmbosserModel m, int cells, int lines, bool duplex, int copies, bool booklet = false)
        {
            if (!m.SendsLayout) return "";
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append('\u001b').Append('D');
            sb.Append("BT0,TD0,LS50");
            if (!booklet) sb.Append(",DP").Append(duplex && m.Duplex ? '2' : '1');
            if (copies > 1) sb.Append(",MC").Append(copies.ToString(ci));
            sb.Append(",PN0");
            if (m.Generation >= 4)
            {
                sb.Append(",CH").Append(cells.ToString(ci)).Append(",LP").Append(lines.ToString(ci)).Append(booklet ? ",BI1,TM0" : ",BI0,TM0");
            }
            else
            {
                sb.Append(",IM").Append(m.Id == "index-4x4-pro-v3" ? "1" : "0").Append(",OM0,TM0,BM0");
            }
            sb.Append(';');
            return sb.ToString();
        }

        /// <summary>Bytes for one print job and how many times to send them (copies the embosser cannot count itself).</summary>
        public static (byte[] Data, int Sends) Job(EmbosserModel m, string brf, int cells, int lines, bool duplex, int copies, bool booklet = false)
        {
            if (m.ThroughDriver) throw new InvalidOperationException(m.Name + " พิมพ์ผ่านไดรเวอร์ Windows (DriverPrinter)");
            copies = Math.Max(1, copies);
            Check(m, brf, cells, lines);
            var sb = new StringBuilder();
            sb.Append(LayoutCommand(m, cells, lines, duplex, copies, booklet));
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
