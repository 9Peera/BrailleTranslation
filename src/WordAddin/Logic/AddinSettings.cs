#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Word add-in settings. Stored as strings (HKCU\Software\ThaiBrailleStudio\Word) by SettingsStore.</summary>
    public sealed class AddinSettings
    {
        public string Table = "th-g1.utb";          // grade 1 is the default
        public string Paper = "a4";
        public int Width;                            // 0 = from paper
        public int Lines;                            // 0 = from paper
        public int Indent = 2;
        public string PageNumbers = "BottomRight";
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

        public static readonly string[] Tables = { "th-g1.utb", "th-g2.ctb", "th-g0.utb" };
        public static readonly string[] TableNames = { "ไทยเกรด 1 (ค่าเริ่มต้น)", "ไทยเกรด 2 (อักษรย่อ)", "ไทยเกรด 0 (ทีละตัวอักษร)" };
        public static readonly string[] Papers = { "a4", "braille-11x11.5", "letter", "a4-landscape", "tractor-11x8.5" };
        public static readonly string[] PaperNames = { "A4 (210 × 297 มม.)", "กระดาษเบรลล์ 11 × 11.5 นิ้ว", "Letter (8.5 × 11 นิ้ว)", "A4 แนวนอน", "กระดาษต่อเนื่อง 11 × 8.5 นิ้ว" };
        public static readonly string[] PageNumberModes = { "None", "BottomRight", "TopRight" };
        public static readonly string[] PageNumberNames = { "ไม่ใส่เลขหน้า", "มุมขวาล่าง", "มุมขวาบน" };

        /// <summary>Paper size in millimetres (for ink print page setup).</summary>
        public static (double W, double H) PaperSize(string paper)
        {
            switch (paper)
            {
                case "braille-11x11.5": return (279.4, 292.1);
                case "letter": return (215.9, 279.4);
                case "a4-landscape": return (297, 210);
                case "tractor-11x8.5": return (279.4, 215.9);
                default: return (210, 297);
            }
        }

        public Dictionary<string, string> ToDictionary()
        {
            var ci = CultureInfo.InvariantCulture;
            return new Dictionary<string, string>
            {
                ["Table"] = Table, ["Paper"] = Paper, ["Width"] = Width.ToString(ci), ["Lines"] = Lines.ToString(ci),
                ["Indent"] = Indent.ToString(ci), ["PageNumbers"] = PageNumbers, ["SpaceWords"] = SpaceWords ? "1" : "0",
                ["ReviewMarks"] = ReviewMarks ? "1" : "0", ["Embosser"] = Embosser ?? "", ["Copies"] = Copies.ToString(ci),
                ["Interline"] = Interline ? "1" : "0", ["ServerPath"] = ServerPath ?? "",
                ["OcrEngine"] = OcrEngine ?? "auto", ["OcrUrl"] = OcrUrl ?? "", ["OcrModel"] = OcrModel ?? "", ["TesseractPath"] = TesseractPath ?? "", ["AutoUpdateOcr"] = AutoUpdateOcr ? "1" : "0",
                ["EmbosserModel"] = EmbosserId ?? "generic", ["EmbosserPaper"] = EmbosserPaper ?? "", ["Duplex"] = Duplex ? "1" : "0",
            };
        }

        public static AddinSettings FromDictionary(IDictionary<string, string> d)
        {
            var s = new AddinSettings();
            if (d == null) return s;
            string v;
            if (d.TryGetValue("Table", out v) && Array.IndexOf(Tables, v) >= 0) s.Table = v;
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

        /// <summary>Cells per line: the explicit value, else the embosser paper's (0 = translator picks from Paper).</summary>
        public int EffectiveCells { get { return Width > 0 ? Width : (Model.Id != "generic" ? Embossers.FindPaper(Model, EmbosserPaper).Cells : 0); } }
        public int EffectiveLines { get { return Lines > 0 ? Lines : (Model.Id != "generic" ? Embossers.FindPaper(Model, EmbosserPaper).Lines : 0); } }

        /// <summary>The profile sent to the BrailleCore service.</summary>
        public ThaiBraille.Client.BrailleProfileOptions ToProfile()
        {
            return new ThaiBraille.Client.BrailleProfileOptions
            {
                Table = Table, Paper = Paper, Indent = Indent, PageNumbers = PageNumbers, SpaceWords = SpaceWords,
                ReviewMarks = ReviewMarks, Width = EffectiveCells > 0 ? EffectiveCells : (int?)null, Lines = EffectiveLines > 0 ? EffectiveLines : (int?)null,
            };
        }
    }
}
