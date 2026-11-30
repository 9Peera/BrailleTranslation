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
        public string Table = "th-g1.utb";          // ไทยเกรด 1 + อังกฤษ UEB เกรด 1 is the default (Translations)
        public string ThaiTable = "th-g1.utb";      // Thai words when the main language is another one
        public string Paper = "a4";                  // file paper type (also the ink print size)
        public int Width;                            // 0 = from paper
        public int Lines;                            // 0 = from paper
        public int Indent = 2;
        public string PageNumbers = "TopLeft";       // braille page number: top left by default
        public string PrintPages = "TopCorner";      // print page references ([[หน้า n]] markers): top right
        public int MarginTop = 1, MarginBottom;      // lines (defaults: A4)
        public int MarginLeft = 2, MarginRight = 1;  // cells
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
        public bool AutoUpdateOcr = true;            // check OCR models/prompt/server model once a day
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
            if (d.TryGetValue("EmbosserPaper", out v)) s.EmbosserPaper = Embossers.FindPaper(Embossers.Find(s.EmbosserId), v).Id;
            s.Duplex = Bool(d, "Duplex", false);
            if (d.TryGetValue("OcrEngine", out v) && Array.IndexOf(OcrEngines, v) >= 0) s.OcrEngine = v;
            if (d.TryGetValue("OcrUrl", out v)) s.OcrUrl = (v ?? "").Trim();
            if (d.TryGetValue("OcrModel", out v)) s.OcrModel = (v ?? "").Trim();
            if (d.TryGetValue("TesseractPath", out v)) s.TesseractPath = (v ?? "").Trim();
            s.AutoUpdateOcr = Bool(d, "AutoUpdateOcr", true);
            if (d.TryGetValue("PrintPages", out v) && Array.IndexOf(PrintPageModes, v) >= 0) s.PrintPages = v;
            if (d.TryGetValue("ReportContact", out v)) s.ReportContact = v ?? "";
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
        public int TextCells { get { return Width > 0 ? Width : Math.Max(1, SelectedPaper.Cells - MarginLeft - MarginRight); } }
        public int TextLines { get { return Lines > 0 ? Lines : Math.Max(1, SelectedPaper.Lines - MarginTop - MarginBottom); } }
        /// <summary>Whole line / page including the margins (what the embosser is set to).</summary>
        public int EffectiveCells { get { return MarginLeft + TextCells + MarginRight; } }
        public int EffectiveLines { get { return MarginTop + TextLines + MarginBottom; } }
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
                FormatRules = Format == "Custom" ? new Dictionary<string, bool>
                {
                    { "collapseSpaces", CollapseSpaces }, { "tidyPunctuation", TidyPunctuation }, { "joinLines", JoinLines },
                    { "detectHeadings", DetectHeadings }, { "detectLists", DetectLists }, { "flushLeftShortLines", FlushLeftShortLines },
                } : null,
                MarginTop = MarginTop, MarginBottom = MarginBottom, MarginLeft = MarginLeft, MarginRight = MarginRight,
                Width = TextCells, Lines = TextLines,
            };
        }
    }
}
