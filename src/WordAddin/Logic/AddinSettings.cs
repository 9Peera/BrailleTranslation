#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Word add-in settings. Stored as strings (HKCU\Software\ThaiBrailleStudio\Word) by SettingsStore.</summary>
    public sealed class AddinSettings
    {
        public string Table = "th-g1.utb";
        /// <summary>Book settings for documents that keep none of their own (Notepad, Notepad++); producer etc. for all.</summary>
        public BookSettings Book = new BookSettings();
        /// <summary>Word: use the document's heading, list and quote styles for the braille layout.</summary>
        public bool UseWordStyles = true;
        /// <summary>Tables (TableStyles) and footnotes (NotePlacements).</summary>
        public string TableStyle = "Auto", NotePlacement = "Paragraph";
        public static readonly string[] TableStyles = { "Auto", "Columns", "Listed" };
        public static readonly string[] TableStyleNames =
        {
            "เป็นคอลัมน์เมื่อพอดีบรรทัด ไม่พอดีจึงเรียงเป็นรายการ (ค่าเริ่มต้น)", "เป็นคอลัมน์เสมอ (กว้างเกินจึงเรียงเป็นรายการ)",
            "เรียงเป็นรายการ: แต่ละแถว แล้ว \"หัวคอลัมน์: ค่า\"",
        };
        public static readonly string[] NotePlacements = { "Paragraph", "Chapter", "End", "Inline" };
        public static readonly string[] NotePlacementNames =
        {
            "หลังย่อหน้าที่อ้างถึง (ค่าเริ่มต้น)", "ท้ายบท (ก่อนหัวเรื่องระดับ 1 ถัดไป)", "รวมไว้ท้ายเอกสาร ใต้หัวเรื่อง \"เชิงอรรถ\"",
            "แทรกในข้อความ ในวงเล็บ",
        };          // ไทยเกรด 1 + อังกฤษ UEB เกรด 1 is the default (Translations)
        public string ThaiTable = "th-g1.utb";      // Thai words when the main language is another one
        public string Paper = "a4";                  // file paper type (also the ink print size)
        public int Width;                            // 0 = from paper
        public int Lines;                            // 0 = from paper
        public int Indent = 2;
        public string PageNumbers = "TopLeft";       // braille page number: top left by default
        public string PrintPages = "TopCorner";      // print page references ([[หน้า n]] markers): top right
        public int MarginTop = 1, MarginBottom;      // lines (defaults: A4); Custom: the top margin chosen
        public int MarginLeft = 2, MarginRight = 1;  // cells; Custom: the left margin chosen
        /// <summary>Where the text sits on the page (PageFit.HAligns / VAligns); the other margin takes the rest.</summary>
        public string HAlign = "Paper", VAlign = "Paper";
        public string PrintPageShortcut = DefaultPrintPageShortcut;
        public string ReportContact = "";            // remembered for the next problem report
        // ---- formatting (การจัดรูปแบบ)
        public string Format = "Auto";               // Auto, Original, Custom
        public bool CollapseSpaces = true, TidyPunctuation = true, JoinLines = true, DetectHeadings = true, DetectLists = true, FlushLeftShortLines = true;
        public string RunningHead = "";              // หัวกระดาษ
        public bool RunningHeadFromTitle;            // Word: the document's Title property when no running head is set
        public bool RunningHeadFirstPage;
        public string HeaderShortcut = DefaultHeaderShortcut;      // Word: insert [[หัวกระดาษ …]]
        public const string DefaultHeaderShortcut = "Ctrl+Alt+Shift+H";
        public static readonly string[] FormatModes = { "Auto", "Original", "Custom" };
        public static readonly string[] FormatNames = { "จัดรูปแบบอัตโนมัติ (แนะนำ)", "ตามต้นฉบับ", "กำหนดเอง" };   // Word: insert a print page reference
        public const string DefaultPrintPageShortcut = "Ctrl+Alt+Shift+P";
        public bool SpaceWords;
        public bool ReviewMarks;
        public string Embosser = "";                 // Windows printer name (Index driver or Generic / Text Only)
        public string EmbosserId = "generic";     // Embossers.All id
        public string EmbosserPaper = "";            // paper of that model; fills cells/lines when Width/Lines are 0
        public bool Duplex;                          // interpoint (both sides), where the model can
        public int Copies = 1;
        public bool Interline = true;                // ink print: text under each braille line
        public string ServerPath = "";
        // OCR for scanned PDFs and images: auto = Typhoon when an API key or a local server is set, else Tesseract if installed.
        public string OcrEngine = "auto";
        public string OcrUrl = "";                   // "" = api.opentyphoon.ai; or a local vLLM/Ollama server, e.g. http://localhost:8000/v1
        public string OcrModel = "";                 // "" = typhoon-ocr
        public string TesseractPath = "";            // "" = find it
        public bool AutoUpdateOcr = true;
        public string TeamFolder = "";               // shared folder of the team's corrections ("" = none)
        public bool TeamApprover;                    // this person approves the team's corrections
        public bool AutoUpdate = true;               // check GitHub Releases for a new version once a week
        // ตามที่เห็น (default): the preview, files and ink print are the text area at the top left, every page full;
        // the page margins are added when embossing. Off: the margins are inside every page and file (as before).
        public bool MarginsAtPrint = true;
        // pictures in Word documents that have no settings of their own: Tactile (default) | Describe | Skip (as before)
        public string Pictures = "Tactile";
        public string LastUpdateCheck = "";          // yyyy-MM-dd            // check OCR models/prompt/server model once a day
        public static readonly string[] OcrEngines = { "auto", "typhoon", "tesseract", "none" };
        public static readonly string[] OcrEngineNames = { "อัตโนมัติ (Typhoon ถ้าตั้งค่าไว้ ไม่เช่นนั้น Tesseract)", "Typhoon OCR", "Tesseract (ออฟไลน์)", "ไม่ใช้ OCR" };

        /// <summary>Paper types for "ส่งออกเป็นไฟล์อักษรเบรลล์" (ids also understood by the translator service).</summary>
        public static readonly string[] Papers = Embossers.FilePapers.Select(p => p.Id).ToArray();
        public static readonly string[] PageNumberModes = { "None", "BottomRight", "TopRight", "TopLeft" };
        public static readonly string[] PageNumberNames = { "ไม่ใส่เลขหน้า", "มุมขวาล่าง", "มุมขวาบน", "มุมซ้ายบน (ค่าเริ่มต้น)" };
        public static readonly string[] PrintPageModes = { "None", "Line", "TopCorner", "Both" };
        public static readonly string[] PrintPageNames =
        {
            "ไม่ใส่หน้าอ้างอิงตาดี",
            "บรรทัดคั่นหน้า: เส้นจุด 3-6 ตามด้วยเลขหน้าตาดี",
            "มุมขวาบนของหน้าอักษรเบรลล์ (ค่าเริ่มต้น; ซ้ายบนเมื่อเลขหน้าอักษรเบรลล์อยู่ขวาบน)",
            "ทั้งบรรทัดคั่นหน้าและมุมบน",
        };

        /// <summary>Paper size in millimetres (for ink print page setup; a booklet prints one page per half sheet).</summary>
        public static (double W, double H) PaperSize(string paper)
        {
            var p = Embossers.FilePapers.FirstOrDefault(x => x.Id == paper) ?? Embossers.FilePapers[0];
            return (p.WidthMm, p.HeightMm);
        }

        /// <summary>The paper in use: the file paper type, or the embosser model's paper.</summary>
        public EmbosserPaper SelectedPaper
        {
            get
            {
                return Model.Id == "generic" ? (Embossers.FilePapers.FirstOrDefault(x => x.Id == Paper) ?? Embossers.FilePapers[0])
                                             : Embossers.FindPaper(Model, EmbosserPaper);
            }
        }

        /// <summary>Margins = the paper's well-centred defaults.</summary>
        public void UsePaperMargins()
        {
            var p = SelectedPaper;
            MarginTop = p.Top; MarginBottom = p.Bottom; MarginLeft = p.Left; MarginRight = p.Right;
        }

        public Dictionary<string, string> ToDictionary()
        {
            var ci = CultureInfo.InvariantCulture;
            return new Dictionary<string, string>
            {
                ["Table"] = Table, ["ThaiTable"] = ThaiTable ?? "th-g1.utb", ["Paper"] = Paper, ["Width"] = Width.ToString(ci), ["Lines"] = Lines.ToString(ci),
                ["Indent"] = Indent.ToString(ci), ["PageNumbers"] = PageNumbers, ["SpaceWords"] = SpaceWords ? "1" : "0",
                ["ReviewMarks"] = ReviewMarks ? "1" : "0", ["Embosser"] = Embosser ?? "", ["Copies"] = Copies.ToString(ci),
                ["Interline"] = Interline ? "1" : "0", ["ServerPath"] = ServerPath ?? "",
                ["OcrEngine"] = OcrEngine ?? "auto", ["OcrUrl"] = OcrUrl ?? "", ["OcrModel"] = OcrModel ?? "", ["TesseractPath"] = TesseractPath ?? "", ["AutoUpdateOcr"] = AutoUpdateOcr ? "1" : "0",
                ["EmbosserModel"] = EmbosserId ?? "generic", ["EmbosserPaper"] = EmbosserPaper ?? "", ["Duplex"] = Duplex ? "1" : "0",
                ["PrintPages"] = PrintPages ?? "TopCorner", ["PrintPageShortcut"] = PrintPageShortcut ?? "", ["ReportContact"] = ReportContact ?? "",
                ["Format"] = Format ?? "Auto", ["CollapseSpaces"] = CollapseSpaces ? "1" : "0", ["TidyPunctuation"] = TidyPunctuation ? "1" : "0",
                ["JoinLines"] = JoinLines ? "1" : "0", ["DetectHeadings"] = DetectHeadings ? "1" : "0", ["DetectLists"] = DetectLists ? "1" : "0",
                ["FlushLeftShortLines"] = FlushLeftShortLines ? "1" : "0", ["RunningHead"] = RunningHead ?? "",
                ["RunningHeadFromTitle"] = RunningHeadFromTitle ? "1" : "0", ["RunningHeadFirstPage"] = RunningHeadFirstPage ? "1" : "0",
                ["HeaderShortcut"] = HeaderShortcut ?? "",
                ["MarginTop"] = MarginTop.ToString(ci), ["MarginBottom"] = MarginBottom.ToString(ci),
                ["MarginLeft"] = MarginLeft.ToString(ci), ["MarginRight"] = MarginRight.ToString(ci),
                ["HAlign"] = HAlign ?? "Paper", ["VAlign"] = VAlign ?? "Paper",
                ["TableStyle"] = TableStyle ?? "Auto", ["NotePlacement"] = NotePlacement ?? "Paragraph",
                ["Book"] = (Book ?? new BookSettings()).Serialize(), ["UseWordStyles"] = UseWordStyles ? "1" : "0",
                ["TeamFolder"] = TeamFolder ?? "", ["TeamApprover"] = TeamApprover ? "1" : "0",
                ["AutoUpdate"] = AutoUpdate ? "1" : "0", ["LastUpdateCheck"] = LastUpdateCheck ?? "",
                ["MarginsAtPrint"] = MarginsAtPrint ? "1" : "0", ["Pictures"] = Pictures ?? "Tactile",
            };
        }

        public static AddinSettings FromDictionary(IDictionary<string, string> d)
        {
            var s = new AddinSettings();
            if (d == null) return s;
            string v;
            if (d.TryGetValue("Table", out v) && Translations.IsKnown(v)) s.Table = v;
            if (d.TryGetValue("ThaiTable", out v) && Translations.SplitThai(v) != null) s.ThaiTable = v;
            if (d.TryGetValue("Paper", out v) && Array.IndexOf(Papers, v) >= 0) s.Paper = v;
            s.Width = Int(d, "Width", 0, 0, 200);
            s.Lines = Int(d, "Lines", 0, 0, 200);
            s.Indent = Int(d, "Indent", 2, 0, 10);
            if (d.TryGetValue("PageNumbers", out v) && Array.IndexOf(PageNumberModes, v) >= 0) s.PageNumbers = v;
            s.SpaceWords = Bool(d, "SpaceWords", false);
            s.ReviewMarks = Bool(d, "ReviewMarks", false);
            if (d.TryGetValue("Embosser", out v)) s.Embosser = v ?? "";
            s.Copies = Int(d, "Copies", 1, 1, 99);
            s.Interline = Bool(d, "Interline", true);
            if (d.TryGetValue("ServerPath", out v)) s.ServerPath = v ?? "";
            if (d.TryGetValue("EmbosserModel", out v)) s.EmbosserId = Embossers.Find(v).Id;
            if (d.TryGetValue("EmbosserPaper", out v) && !string.IsNullOrEmpty(v)) s.EmbosserPaper = Embossers.FindPaper(Embossers.Find(s.EmbosserId), v).Id;
            s.Duplex = Bool(d, "Duplex", false);
            if (d.TryGetValue("Book", out v)) s.Book = BookSettings.Parse(v);
            s.UseWordStyles = Bool(d, "UseWordStyles", true);
            if (d.TryGetValue("TableStyle", out v) && Array.IndexOf(TableStyles, v) >= 0) s.TableStyle = v;
            if (d.TryGetValue("NotePlacement", out v) && Array.IndexOf(NotePlacements, v) >= 0) s.NotePlacement = v;
            if (d.TryGetValue("OcrEngine", out v) && Array.IndexOf(OcrEngines, v) >= 0) s.OcrEngine = v;
            if (d.TryGetValue("OcrUrl", out v)) s.OcrUrl = (v ?? "").Trim();
            if (d.TryGetValue("OcrModel", out v)) s.OcrModel = (v ?? "").Trim();
            if (d.TryGetValue("TesseractPath", out v)) s.TesseractPath = (v ?? "").Trim();
            s.AutoUpdateOcr = Bool(d, "AutoUpdateOcr", true);
            if (d.TryGetValue("PrintPages", out v) && Array.IndexOf(PrintPageModes, v) >= 0) s.PrintPages = v;
            if (d.TryGetValue("ReportContact", out v)) s.ReportContact = v ?? "";
            if (d.TryGetValue("TeamFolder", out v)) s.TeamFolder = (v ?? "").Trim();
            s.TeamApprover = Bool(d, "TeamApprover", false);
            s.AutoUpdate = Bool(d, "AutoUpdate", true);
            s.MarginsAtPrint = Bool(d, "MarginsAtPrint", true);
            if (d.TryGetValue("Pictures", out v) && WordPictures.DefaultModes.Contains(v)) s.Pictures = v;
            if (d.TryGetValue("LastUpdateCheck", out v)) s.LastUpdateCheck = v ?? "";
            if (d.TryGetValue("Format", out v) && Array.IndexOf(FormatModes, v) >= 0) s.Format = v;
            s.CollapseSpaces = Bool(d, "CollapseSpaces", true); s.TidyPunctuation = Bool(d, "TidyPunctuation", true);
            s.JoinLines = Bool(d, "JoinLines", true); s.DetectHeadings = Bool(d, "DetectHeadings", true);
            s.DetectLists = Bool(d, "DetectLists", true); s.FlushLeftShortLines = Bool(d, "FlushLeftShortLines", true);
            if (d.TryGetValue("RunningHead", out v)) s.RunningHead = v ?? "";
            s.RunningHeadFromTitle = Bool(d, "RunningHeadFromTitle", false); s.RunningHeadFirstPage = Bool(d, "RunningHeadFirstPage", false);
            if (d.TryGetValue("HeaderShortcut", out v)) s.HeaderShortcut = v == "" || KeyShortcut.TryParse(v, out _, out _) ? v : DefaultHeaderShortcut;
            if (d.TryGetValue("PrintPageShortcut", out v)) s.PrintPageShortcut = v == "" || KeyShortcut.TryParse(v, out _, out _) ? v : DefaultPrintPageShortcut;
            if (d.ContainsKey("MarginTop"))
            {
                s.MarginTop = Int(d, "MarginTop", 0, 0, 20); s.MarginBottom = Int(d, "MarginBottom", 0, 0, 20);
                s.MarginLeft = Int(d, "MarginLeft", 0, 0, 20); s.MarginRight = Int(d, "MarginRight", 0, 0, 20);
            }
            else s.UsePaperMargins();        // settings from before margins existed
            if (d.TryGetValue("HAlign", out v) && Array.IndexOf(PageFit.HAligns, v) >= 0) s.HAlign = v;
            else if (d.ContainsKey("MarginLeft")) s.FromFixedMargins(true, false);     // settings from before aligned layout
            if (d.TryGetValue("VAlign", out v) && Array.IndexOf(PageFit.VAligns, v) >= 0) s.VAlign = v;
            else if (d.ContainsKey("MarginTop")) s.FromFixedMargins(false, true);
            return s;
        }

        private static int Int(IDictionary<string, string> d, string k, int def, int min, int max)
        {
            string v; int n;
            if (!d.TryGetValue(k, out v) || !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return def;
            if (n == 0 && min == 0) return 0;
            return n < min || n > max ? def : n;
        }

        private static bool Bool(IDictionary<string, string> d, string k, bool def)
        {
            string v;
            return d.TryGetValue(k, out v) ? v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : def;
        }

        public EmbosserModel Model { get { return Embossers.Find(EmbosserId); } }

        /// <summary>Characters of text per line: the explicit value, else what the paper holds inside the margins.</summary>
        public int TextCells { get { return Fit().Cells; } }
        public int TextLines { get { return Fit().Lines; } }

        /// <summary>The page as laid out: text size and the four margins, from the paper, the size and the alignment.</summary>
        public PageFit.Layout Fit()
        {
            return PageFit.Compute(SelectedPaper, Width, Lines, HAlign, VAlign, MarginLeft, MarginTop);
        }

        /// <summary>Old settings kept four fixed margins: keep the text where it was (custom left/top, same size).</summary>
        private void FromFixedMargins(bool horizontal, bool vertical)
        {
            var p = SelectedPaper;
            if (horizontal)
            {
                HAlign = "Custom";
                if (Width == 0 && MarginLeft + MarginRight != p.Left + p.Right) Width = Math.Max(1, p.Cells - MarginLeft - MarginRight);
            }
            if (vertical)
            {
                VAlign = "Custom";
                if (Lines == 0 && MarginTop + MarginBottom != p.Top + p.Bottom) Lines = Math.Max(1, p.Lines - MarginTop - MarginBottom);
            }
        }
        /// <summary>Whole line / page including the margins (what the embosser is set to).</summary>
        public int EffectiveCells { get { var f = Fit(); return f.Left + f.Cells + f.Right; } }
        public int EffectiveLines { get { var f = Fit(); return f.Top + f.Lines + f.Bottom; } }
        public bool Booklet { get { return SelectedPaper.Booklet; } }

        /// <summary>The profile sent to the BrailleCore service.</summary>
        public ThaiBraille.Client.BrailleProfileOptions ToProfile()
        {
            return new ThaiBraille.Client.BrailleProfileOptions
            {
                Table = Table, ThaiTable = Translations.SplitThai(Table) == null ? ThaiTable : null, Indent = Indent, PageNumbers = PageNumbers, SpaceWords = SpaceWords,
                ReviewMarks = ReviewMarks, PrintPages = PrintPages ?? "TopCorner",
                Format = Format ?? "Auto", RunningHead = string.IsNullOrWhiteSpace(RunningHead) ? null : RunningHead.Trim(),
                RunningHeadFirstPage = RunningHeadFirstPage,
                Tables = TableStyle ?? "Auto", Notes = NotePlacement ?? "Paragraph",
                FormatRules = Format == "Custom" ? new Dictionary<string, bool>
                {
                    { "collapseSpaces", CollapseSpaces }, { "tidyPunctuation", TidyPunctuation }, { "joinLines", JoinLines },
                    { "detectHeadings", DetectHeadings }, { "detectLists", DetectLists }, { "flushLeftShortLines", FlushLeftShortLines },
                } : null,
                MarginTop = Fit().Top, MarginBottom = Fit().Bottom, MarginLeft = Fit().Left, MarginRight = Fit().Right,
                Width = TextCells, Lines = TextLines,
                TeamFolder = string.IsNullOrWhiteSpace(TeamFolder) ? null : TeamFolder.Trim(),
                MarginsAtPrint = MarginsAtPrint,
            };
        }

        /// <summary>The text area and margins in words, for the emboss confirmation.</summary>
        public string DescribeLayout()
        {
            var f = Fit();
            var text = string.Format("เนื้อหา {0} ตัวอักษร × {1} บรรทัด · กระดาษ {2} × {3}", f.Cells, f.Lines, f.Left + f.Cells + f.Right, f.Top + f.Lines + f.Bottom);
            return text + (MarginsAtPrint
                ? string.Format(" · ขอบบน {0} ซ้าย {1} (ใส่ตอนส่งพิมพ์)", f.Top, f.Left)
                : string.Format(" · ขอบบน {0} ซ้าย {1} (อยู่ในหน้าแล้ว)", f.Top, f.Left));
        }
    }

    /// <summary>
    /// Flexible page layout: the paper holds C cells × L lines; the text is W × H (0 = the paper's balanced size)
    /// and sits left / centre / right (top / centre / bottom) or at a chosen margin; the margin on the other side
    /// takes what is left, so the text never runs off the paper and moving it never changes its size.
    /// </summary>
    public static class PageFit
    {
        public static readonly string[] HAligns = { "Paper", "Centre", "Left", "Right", "Custom" };
        public static readonly string[] HAlignNames =
        {
            "ขอบซ้ายตามกระดาษ ที่เหลือไปอยู่ขอบขวา (ค่าเริ่มต้น)", "กึ่งกลาง", "ชิดซ้าย (ที่เหลือไปอยู่ขอบขวา)",
            "ชิดขวา (ที่เหลือไปอยู่ขอบซ้าย)", "กำหนดขอบซ้ายเอง (ที่เหลือไปอยู่ขอบขวา)",
        };
        public static readonly string[] VAligns = { "Paper", "Centre", "Top", "Bottom", "Custom" };
        public static readonly string[] VAlignNames =
        {
            "ขอบบนตามกระดาษ ที่เหลือไปอยู่ขอบล่าง (ค่าเริ่มต้น)", "กึ่งกลาง", "ชิดบน (ที่เหลือไปอยู่ขอบล่าง)",
            "ชิดล่าง (ที่เหลือไปอยู่ขอบบน)", "กำหนดขอบบนเอง (ที่เหลือไปอยู่ขอบล่าง)",
        };

        public struct Layout
        {
            public int Cells, Lines, Left, Right, Top, Bottom, PaperCells, PaperLines;
            public bool Clamped;   // the size asked for was larger than the paper

            /// <summary>"ข้อความ 40 × 26 · ขอบซ้าย 1 ขวา 1 บน 1 ล่าง 1 · กระดาษพิมพ์ได้ 42 × 28"</summary>
            public string Describe()
            {
                return string.Format("ข้อความ {0} ตัวอักษร × {1} บรรทัด · ขอบซ้าย {2} ขวา {3} · ขอบบน {4} ล่าง {5} · กระดาษพิมพ์ได้ {6} × {7}",
                    Cells, Lines, Left, Right, Top, Bottom, PaperCells, PaperLines)
                    + (Clamped ? " — ขนาดที่ตั้งไว้เกินกระดาษ จึงลดให้พอดี" : "");
            }
        }

        public static Layout Compute(EmbosserPaper p, int width, int lines, string hAlign, string vAlign, int customLeft, int customTop)
        {
            var f = new Layout { PaperCells = p.Cells, PaperLines = p.Lines };
            int defW = p.Cells - p.Left - p.Right, defH = p.Lines - p.Top - p.Bottom;
            f.Cells = width > 0 ? width : defW;
            f.Lines = lines > 0 ? lines : defH;
            if (f.Cells > p.Cells) { f.Cells = p.Cells; f.Clamped = true; }
            if (f.Lines > p.Lines) { f.Lines = p.Lines; f.Clamped = true; }
            f.Cells = Math.Max(1, f.Cells); f.Lines = Math.Max(1, f.Lines);
            int a, b;
            Place(p.Cells, f.Cells, hAlign, customLeft, p.Left, p.Right, defW, p.Booklet, out a, out b);
            f.Left = a; f.Right = b;
            Place(p.Lines, f.Lines, vAlign, customTop, p.Top, p.Bottom, defH, false, out a, out b);
            f.Top = a; f.Bottom = b;
            return f;
        }

        /// <summary>Margins before/after a text of <paramref name="size"/> on <paramref name="capacity"/>.</summary>
        public static void Place(int capacity, int size, string align, int custom, int niceA, int niceB, int niceSize, bool binding, out int a, out int b)
        {
            int extra = Math.Max(0, capacity - size);
            switch (align)
            {
                case "Left": case "Top": a = 0; break;
                case "Right": case "Bottom": a = extra; break;
                case "Centre": a = (extra + 1) / 2; break;
                case "Custom": a = Math.Max(0, Math.Min(extra, custom)); break;
                default:
                    // the paper's own left (top) margin, binding side included for booklets; the other side takes the rest
                    a = Math.Min(extra, niceA);
                    break;
            }
            b = extra - a;
        }
    }
}
