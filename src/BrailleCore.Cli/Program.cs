using System.Text;
using System.Text.Json;
using ThaiBraille.Core;
using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Import;
using ThaiBraille.Core.Import.Ocr;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

try { return Cli.Run(args); }
catch (Exception ex) when (ex is ArgumentException or FormatException or FileNotFoundException or DirectoryNotFoundException or DllNotFoundException or InvalidOperationException)
{
    Console.Error.WriteLine("ข้อผิดพลาด / error: " + ex.Message);
    return 2;
}

static class Cli
{
    const string Help = """
        tbs — ThaiBraille Studio BrailleCore CLI (ระยะ 1)

          tbs info
          tbs segment  (-t "ข้อความ" | -f file.txt) [--rules-db db] [--doc-rules rules.json]
          tbs import <ไฟล์|โฟลเดอร์> [-o out.md] [--ocr auto|typhoon|tesseract|none] [--ocr-url URL] [--ocr-model M]
                        [--force-ocr] [--langs tha+eng]   TXT, MD, HTML, EPUB, DAISY 2.02/3, DOCX, PDF, ภาพ (OCR)
                        Typhoon OCR: API key ใน TYPHOON_API_KEY หรือ --ocr-url ของเครื่องที่รันโมเดลเอง (vLLM/Ollama)
          tbs ocr status | update | test | key [--clear] [--ocr-url URL] [--ocr-model M] [--offline]
                        key: บันทึก API key ของ Typhoon (พิมพ์แล้วกด Enter, เก็บแบบเข้ารหัส ใช้ร่วมกันทุกโปรแกรม)
                        test: ทดสอบการเชื่อมต่อ Typhoon OCR (key, เซิร์ฟเวอร์, โมเดลที่ใช้ได้)
                        อัปเดต OCR: โมเดล Tesseract (tessdata_best tha/eng), prompt และโมเดล Typhoon OCR, แจ้ง Tesseract รุ่นใหม่
          tbs back <ไฟล์ .brf|.pef|.txt> | -t "⠛⠥…" [--table th-g1.utb] [-o out.txt]
                        แปลกลับอักษรเบรลล์เป็นข้อความไทย (เกรด 0/1/2; หัวเรื่อง, ย่อหน้า, ตัดเลขหน้า)
          tbs repair (-t "ข้อความ" | -f file) [--ocr]   ซ่อมช่องว่างและตัวอักษรลอยภาษาไทย (--ocr: ช่องว่างเดี่ยวไม่แน่นอน)
          tbs translate (-t "ข้อความ" | -f ไฟล์ใดก็ได้ที่ import ได้) [-o out.brf|.pef|.txt] [ตัวเลือก OCR เหมือน import]
                        [--table th-g0.utb|th-g1.utb|th-g2.ctb] [--width 40] [--lines 25] [--paper a4|a3|a4-booklet|…]
                        [--space-words] [--indent 2] [--review-marks] [--rules-db db] [--doc-rules rules.json]
                        [--page-numbers none|bottom|top|topleft] [--markdown]   (ไฟล์ .md เปิด --markdown ให้อัตโนมัติ)
                        [--print-pages corner|line|both|none]   หน้าอ้างอิงตาดีจากเครื่องหมาย [[หน้า 12]] ในข้อความ
                        [--margin-top n] [--margin-bottom n] [--margin-left n] [--margin-right n]   ระยะขอบ (บรรทัด/ตัวอักษร)
                        [--layout auto|original]   จัดรูปแบบอัตโนมัติ (ค่าเริ่มต้น) หรือตามต้นฉบับ
                        [--running-head "ข้อความ"] [--running-head-first-page]   หัวกระดาษ
          tbs rules add --word คำ (--dots 1245-136 | --cells ⠛⠥ | --text "ถูก|วาง")
                        [--table th-g2.ctb|*] [--scope user|organization|document] [--note ...] [--db path]
          tbs rules list|export <file>|import <file>|disable <id>|history <id>|check [--db path] [--table ...]
          tbs dots 1245-136 | tbs dots ⠛⠥ | tbs chord FDJ
          tbs corpus <corpus.json> [--table ...]     run a test corpus (segmentation + braille golden)
          tbs serve [--pipe name] [--stdio] [--rules-db db]   บริการ JSON-RPC สำหรับ Word / Notepad++ / NVDA

        ค่าเริ่มต้น: ตาราง th-g1.utb, 40 ช่อง x 25 บรรทัด, เขียนคำไทยติดกันตามต้นฉบับ
        ฐานข้อมูลคำแก้ของผู้ใช้: %AppData%/ThaiBrailleStudio/corrections.db
        """;

    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { Console.WriteLine(Help); return 0; }
        var o = Opts.Parse(args.Skip(1).ToArray());
        return args[0] switch
        {
            "info" => Info(),
            "segment" => Segment(o),
            "translate" => Translate(o),
            "import" => Import(o),
            "ocr" => Ocr(o),
            "repair" => Repair(o),
            "back" => Back(o),
            "tables" => ListTables(),
            "backtest" => BackTest(o),
            "rules" => Rules(o),
            "dots" => Dots(o),
            "chord" => Chord(o),
            "corpus" => Corpus(o),
            "corpus-fill" => CorpusFill(o),
            "serve" => Serve(o),
            _ => throw new ArgumentException($"Unknown command '{args[0]}'. Run 'tbs help'."),
        };
    }

    static int Info()
    {
        Console.WriteLine($"BrailleCore {typeof(BrailleEngine).Assembly.GetName().Version}");
        Console.WriteLine($"liblouis   {Louis.Version} (widechar {Louis.WidecharSize} bytes)");
        Console.WriteLine($"data       {DataPaths.Root}");
        var seg = ThaiSegmenter.LoadDefault();
        Console.WriteLine($"words      {seg.Words.Count:N0}");
        Console.WriteLine($"ICU        {string.Join(" | ", Icu.WordSpans("ทดสอบตัดคำ").Select(s => "ทดสอบตัดคำ"[s.Start..s.End]))}");
        return 0;
    }

    static string InputText(Opts o)
    {
        if (o.Get("-t") is string t) return t;
        if (o.Get("-f") is not string f) throw new ArgumentException("Give -t \"text\" or -f file.");
        if (!IsRichInput(f)) return File.ReadAllText(f);
        var doc = ImportFile(f, o);
        return doc.Text;
    }

    static bool IsRichInput(string f) => Directory.Exists(f) || (DocumentImporter.CanImport(f) && !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));

    static ImportedDocument ImportFile(string path, Opts o)
    {
        var ocr = OcrFactory.Create(o.Get("--ocr") ?? "auto", o.Get("--ocr-url"), o.Get("--ocr-model"), null, null, o.Get("--langs"));
        var doc = DocumentImporter.Import(path, new ImportOptions
        {
            Ocr = ocr, ForceOcr = o.Has("--force-ocr"), Progress = m => Console.Error.WriteLine("   " + m),
        });
        Console.Error.WriteLine($"-- นำเข้า {doc.Format}: \"{doc.Title}\"" + (doc.PageCount > 0 ? $", {doc.PageCount} หน้า" : "") +
            (doc.OcrPages.Count > 0 ? $", OCR {doc.OcrPages.Count} หน้า" : ""));
        foreach (var w in doc.Warnings) Console.Error.WriteLine("   ! " + w);
        if (doc.SpacesRemoved + doc.MarksMoved + doc.MarksDropped > 0)
            Console.Error.WriteLine($"   ซ่อมภาษาไทย: ลบช่องว่างเกิน {doc.SpacesRemoved}, ย้ายตัวอักษรลอย {doc.MarksMoved}, ตัดตัวอักษรลอย {doc.MarksDropped}");
        return doc;
    }

    static int Ocr(Opts o)
    {
        var cmd = o.Positional.FirstOrDefault() ?? "status";
        if (cmd == "status")
        {
            var st = OcrUpdater.State();
            Console.WriteLine($"โฟลเดอร์ OCR: {OcrUpdater.Root}");
            Console.WriteLine($"ตรวจล่าสุด: {st["lastCheck"]?.GetValue<string>() ?? "ยังไม่เคย"}");
            Console.WriteLine($"Tesseract: {OcrUpdater.TesseractVersion(null) ?? "ไม่พบ"} ({TesseractOcr.Find() ?? "-"})");
            Console.WriteLine($"โมเดล Tesseract ของ Thai Braille Studio: {(TesseractOcr.TessdataDir("tha+eng") ?? "ยังไม่ได้ดาวน์โหลด (tbs ocr update)")}");
            Console.WriteLine($"Typhoon OCR prompt: {(OcrUpdater.VerifiedPrompt() != null ? "ฉบับที่ดาวน์โหลด" : "ฉบับในโปรแกรม")}");
            Console.WriteLine($"Typhoon OCR โมเดล: {OcrUpdater.ChosenModel(o.Get("--ocr-url")) ?? TyphoonOcr.DefaultModel}");
            Console.WriteLine($"Typhoon API key: {(TyphoonOcr.ResolveKey(null).Length > 0 ? "ตั้งไว้แล้ว" : "ยังไม่ได้ตั้ง (tbs ocr key)")}");
            return 0;
        }
        if (cmd == "key")
        {
            if (o.Has("--clear")) { SecretStore.SaveTyphoonKey(null); Console.WriteLine("ลบ API key แล้ว"); return 0; }
            Console.Error.Write("วาง API key ของ Typhoon แล้วกด Enter: ");
            var sb = new StringBuilder();
            if (Console.IsInputRedirected) sb.Append(Console.ReadLine());
            else
                while (true)
                {
                    var k = Console.ReadKey(intercept: true);
                    if (k.Key == ConsoleKey.Enter) break;
                    if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
                    sb.Append(k.KeyChar);
                }
            Console.Error.WriteLine();
            var key = sb.ToString().Trim();
            if (key.Length == 0) throw new ArgumentException("ยังไม่ได้ใส่ key");
            var (ok, msg, _) = OcrUpdater.TestTyphoon(o.Get("--ocr-url"), key, o.Get("--ocr-model"));
            Console.WriteLine(msg);
            if (!ok) { Console.WriteLine("ยังไม่ได้บันทึก key — แก้ปัญหาแล้วลองใหม่"); return 5; }
            SecretStore.SaveTyphoonKey(key);
            Console.WriteLine("บันทึก API key แล้ว (เข้ารหัสสำหรับผู้ใช้ Windows คนนี้)");
            return 0;
        }
        if (cmd == "test")
        {
            var (ok, msg, _) = OcrUpdater.TestTyphoon(o.Get("--ocr-url"), null, o.Get("--ocr-model"));
            Console.WriteLine(msg);
            return ok ? 0 : 5;
        }
        if (cmd != "update") throw new ArgumentException("tbs ocr status | update | test | key");
        var r = OcrUpdater.Update(new OcrUpdater.Options
        {
            TyphoonUrl = o.Get("--ocr-url"), TyphoonModel = o.Get("--ocr-model"), Offline = o.Has("--offline"),
        });
        Console.WriteLine($"manifest: {r.ManifestSource}");
        Console.WriteLine(r.ToString());
        return r.Errors.Count == 0 ? 0 : 4;
    }

    /// <summary>tbs backtest [--table t|all] [--corpus file] [--misses]: how well braille is read back.</summary>
    static int BackTest(Opts o)
    {
        var seg = ThaiSegmenter.LoadDefault();
        var corpus = o.Get("--corpus") ?? DataPaths.Corpus("thai-english-sentences.txt");
        var sentences = File.ReadLines(corpus).Where(l => l.Trim().Length > 0 && !l.StartsWith('#')).ToList();
        var tables = (o.Get("--table") ?? "all") == "all"
            ? TableCatalog.All.Where(t => t.ThaiGrade != null).Select(t => t.File).ToList()
            : new List<string> { o.Get("--table")! };
        foreach (var t in tables)
        {
            var sc = BackAccuracy.Measure(t, sentences, seg);
            Console.WriteLine(sc);
            if (o.Has("--misses")) foreach (var (e, a) in sc.Misses) Console.WriteLine($"    {e}\n  → {a}");
        }
        return 0;
    }

    static int ListTables()
    {
        foreach (var t in TableCatalog.All) Console.WriteLine($"{t.File,-24} {t.DisplayName}");
        return 0;
    }

    static int Back(Opts o)
    {
        var table = o.Get("--table") ?? "th-g1.utb";
        var bt = BackTranslator.For(table, ThaiSegmenter.LoadDefault());
        string text;
        if (o.Get("-t") is string cells) text = bt.Decode(cells.Any(c => c >= '\u2800' && c <= '\u28FF') ? cells : BrailleReader.FromBrf(cells));
        else
        {
            var path = o.Positional.FirstOrDefault() ?? o.Get("-f") ?? throw new ArgumentException("tbs back <file> หรือ -t \"⠛⠥\"");
            text = BrailleReader.BackTranslateFile(path, bt);
        }
        if (o.Get("-o") is string outPath) File.WriteAllText(outPath, text + "\n", new UTF8Encoding(false));
        else Console.WriteLine(text);
        return 0;
    }

    static int Repair(Opts o)
    {
        var text = o.Get("-t") ?? (o.Get("-f") is string f ? File.ReadAllText(f) : throw new ArgumentException("Give -t \"text\" or -f file."));
        var r = new ThaiBraille.Core.Text.ThaiRepair(ThaiSegmenter.LoadDefault()).Repair(text, o.Has("--ocr"));
        Console.WriteLine(r.Text);
        Console.Error.WriteLine($"-- ลบช่องว่าง {r.SpacesRemoved} | ย้ายตัวอักษรลอย {r.MarksMoved} | ตัดตัวอักษรลอยที่ไม่มีที่เกาะ {r.MarksDropped}");
        return 0;
    }

    static int Import(Opts o)
    {
        var path = o.Positional.FirstOrDefault() ?? o.Get("-f") ?? throw new ArgumentException("tbs import <ไฟล์>");
        var doc = ImportFile(path, o);
        if (o.Get("-o") is string outPath) File.WriteAllText(outPath, doc.Text + "\n", new UTF8Encoding(false));
        else Console.WriteLine(doc.Text);
        return doc.Text.Trim().Length == 0 ? 3 : 0;
    }

    static BrailleProfile Profile(Opts o)
    {
        var p = new BrailleProfile
        {
            Table = o.Get("--table") ?? (o.Get("--thai") is string g ? TableCatalog.ThaiWith(g, o.Get("--english"))
                : o.Get("--english") is string e ? TableCatalog.ThaiWith("g1", e) : "th-g1.utb"),
            ThaiTable = o.Get("--thai-table") ?? "th-g1.utb",
            CellsPerLine = o.Int("--width", 40),
            LinesPerPage = o.Int("--lines", 25),
            ParagraphIndent = o.Int("--indent", 2),
            SpaceBetweenThaiWords = o.Has("--space-words"),
            ReviewMarks = o.Has("--review-marks"),
            MarkdownHeadings = o.Has("--markdown") || (o.Get("-f") is string f && (f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || IsRichInput(f))),
            PageNumbers = (o.Get("--page-numbers") ?? "none").ToLowerInvariant() switch
            {
                "none" => PageNumberPosition.None,
                "bottom" => PageNumberPosition.BottomRight,
                "top" => PageNumberPosition.TopRight,
                "topleft" or "top-left" or "left" => PageNumberPosition.TopLeft,
                var x => throw new ArgumentException($"--page-numbers {x}: use none, bottom, top or topleft"),
            },
            PrintPages = (o.Get("--print-pages") ?? "corner").ToLowerInvariant() switch
            {
                "none" => PrintPagePosition.None,
                "line" => PrintPagePosition.Line,
                "corner" => PrintPagePosition.TopCorner,
                "both" => PrintPagePosition.Both,
                var x => throw new ArgumentException($"--print-pages {x}: use none, line, corner or both"),
            },
            Format = (o.Get("--layout") ?? "auto").ToLowerInvariant() switch
            {
                "auto" => FormatMode.Auto, "original" => FormatMode.Original,
                var x => throw new ArgumentException($"--layout {x}: use auto or original"),
            },
            RunningHead = o.Get("--running-head"), RunningHeadFirstPage = o.Has("--running-head-first-page"),
            Tables = o.Get("--tables") is string tst ? Enum.Parse<TableStyle>(tst, true) : TableStyle.Auto,
            Notes = o.Get("--notes") is string nst ? Enum.Parse<NotePlacement>(nst, true) : NotePlacement.Paragraph,
            Book = new BookOptions
            {
                Cover = o.Has("--cover"), Contents = o.Has("--contents"),
                VolumePages = int.TryParse(o.Get("--volume-pages"), out var vp) ? vp : 0, RestartNumbers = o.Has("--restart-numbers"),
                Title = o.Get("--book-title"), Author = o.Get("--book-author"), Producer = o.Get("--producer"),
                Transcriber = o.Get("--transcriber"), Proofreader = o.Get("--proofreader"), Year = o.Get("--year"), Note = o.Get("--note"),
            },
            MarginTop = o.Int("--margin-top", 0), MarginBottom = o.Int("--margin-bottom", 0),
            MarginLeft = o.Int("--margin-left", 0), MarginRight = o.Int("--margin-right", 0),
        };
        if (o.Get("--paper") is string paper)
        {
            if (!BrailleProfile.Papers.TryGetValue(paper, out var pt)) throw new ArgumentException($"Unknown paper '{paper}'. Use: {string.Join(", ", BrailleProfile.Papers.Keys)}");
            p = p with
            {
                MarginTop = o.Int("--margin-top", pt.Top), MarginBottom = o.Int("--margin-bottom", pt.Bottom),
                MarginLeft = o.Int("--margin-left", pt.Left), MarginRight = o.Int("--margin-right", pt.Right),
            };
            p = p with
            {
                CellsPerLine = o.Has("--width") ? p.CellsPerLine + p.MarginLeft + p.MarginRight : pt.Cells,
                LinesPerPage = o.Has("--lines") ? p.LinesPerPage + p.MarginTop + p.MarginBottom : pt.Lines,
            };
        }
        else p = p with   // --width / --lines are characters and lines of text; margins go around them
        {
            CellsPerLine = p.CellsPerLine + p.MarginLeft + p.MarginRight,
            LinesPerPage = p.LinesPerPage + p.MarginTop + p.MarginBottom,
        };
        return p;
    }

    static RuleSet? LoadRules(Opts o, string table, out CorrectionStore? store)
    {
        store = null;
        var levels = new List<IEnumerable<CorrectionRule>>();
        var dbPath = o.Get("--rules-db") ?? (File.Exists(CorrectionStore.DefaultUserPath()) ? CorrectionStore.DefaultUserPath() : null);
        if (dbPath is not null) { store = new CorrectionStore(dbPath); levels.Add(store.All()); }
        if (o.Get("--doc-rules") is string doc)
            levels.Add(RuleSet.LoadJson(doc).Select(r => r with { Scope = RuleScope.Document }));
        return levels.Count == 0 ? null : RuleSet.Build(table, levels.ToArray());
    }

    static int Segment(Opts o)
    {
        var engine = BrailleEngine.CreateDefault(Profile(o));
        var rules = LoadRules(o, engine.Profile.Table, out var store);
        using var _ = store;
        var r = engine.Translate(InputText(o), rules);
        var sb = new StringBuilder();
        for (int i = 0; i < r.Segments.Count; i++)
        {
            var s = r.Segments[i];
            if (s.Kind == SegmentKind.Newline) { sb.Append('\n'); continue; }
            if (i > 0 && s.IsThaiWord && r.Segments[i - 1].IsThaiWord) sb.Append('|');
            sb.Append(s.Replacement ?? s.Text);
            if (s.RuleId is not null) sb.Append("{แก้}");
            if (s.Flags.HasFlag(ReviewFlag.SegmentationDisputed)) sb.Append("[?]");
            if (s.Flags.HasFlag(ReviewFlag.UnknownWord)) sb.Append("[*]");
        }
        Console.WriteLine(sb.ToString());
        Console.WriteLine($"-- คำ {r.Segments.Count(s => s.IsThaiWord)} | ต้องตรวจ {r.ReviewItems.Count()} ([?] ตัวตัดคำเห็นไม่ตรงกัน, [*] ไม่มีในพจนานุกรม) | แก้แล้ว {r.AppliedRuleIds.Count}");
        if (r.Normalized.Changes.Count > 0) Console.WriteLine("-- normalize: " + string.Join(", ", r.Normalized.Changes));
        return 0;
    }

    static int Translate(Opts o)
    {
        var engine = BrailleEngine.CreateDefault(Profile(o));
        var rules = LoadRules(o, engine.Profile.Table, out var store);
        var text = InputText(o);
        var r = engine.Translate(text, rules);
        store?.RecordUses(r.AppliedRuleIds.Where(id => id > 0));
        store?.Dispose();
        var outPath = o.Get("-o");
        string ext = outPath is null ? ".txt" : Path.GetExtension(outPath).ToLowerInvariant();
        string payload = ext switch
        {
            ".brf" => BrailleWriters.ToBrf(r.Document),
            ".pef" => BrailleWriters.ToPef(r.Document, Path.GetFileNameWithoutExtension(outPath!), source: SourceMap.Build(r, engine.Profile.Table)),
            _ => BrailleWriters.ToUnicodeText(r.Document, engine.Profile.ReviewMarks),
        };
        if (outPath is null) Console.Write(payload);
        else
        {
            File.WriteAllText(outPath, payload, new UTF8Encoding(false));
            // the print text beside a BRF, for reading it back exactly (tbs back)
            if (ext == ".brf" && !o.Has("--no-source")) File.WriteAllText(outPath + SourceMap.Extension, SourceMap.Build(r, engine.Profile.Table), new UTF8Encoding(false));
        }
        var d = r.Document;
        var checks = Proofing.Check(r, engine.Profile);
        foreach (var c in checks) Console.Error.WriteLine($"   ตรวจ: {c.Message}" + (c.Page.Length > 0 ? $" (หน้า {c.Page})" : ""));
        if (d.Volumes.Count > 1) Console.Error.WriteLine("   " + string.Join(" | ", d.Volumes.Select(v => $"เล่ม {v.Number}: {v.PageCount} หน้า (หน้า {v.FirstBraille}–{v.LastBraille})")));
        Console.Error.WriteLine($"-- {engine.Profile.Table}, {d.CellsPerLine}x{d.LinesPerPage}: {d.Pages.Count} หน้า, {d.AllLines.Count()} บรรทัด | ตัดคำยาวที่พยางค์ {d.LongWordSplits} | ตัดกลางคำ (ต้องตรวจ) {d.HardSplits} | ต้องตรวจ {r.ReviewItems.Count()} | ใช้คำแก้ {r.AppliedRuleIds.Count}" + (outPath is null ? "" : $" → {outPath}"));
        return 0;
    }

    static int Rules(Opts o)
    {
        var sub = o.Positional.FirstOrDefault() ?? "list";
        using var store = new CorrectionStore(o.Get("--db") ?? CorrectionStore.DefaultUserPath());
        switch (sub)
        {
            case "add":
            {
                var word = o.Get("--word") ?? throw new ArgumentException("--word is required");
                var table = o.Get("--table");
                CorrectionRule rule;
                if (o.Get("--text") is string txt)
                    rule = new CorrectionRule { Kind = RuleKind.Text, Source = word, Result = txt, Table = table ?? "*" };
                else
                {
                    var cells = o.Get("--cells") ?? (o.Get("--dots") is string d ? BrailleCells.FromDots(d) : throw new ArgumentException("Give --dots, --cells or --text"));
                    rule = new CorrectionRule { Kind = RuleKind.Braille, Source = word, Result = BrailleCells.Parse(cells), Table = table ?? "th-g1.utb", TableVersion = Louis.Version };
                }
                var scope = Enum.Parse<RuleScope>(o.Get("--scope") ?? "user", true);
                rule = rule with
                {
                    Scope = scope,
                    Status = RuleStatus.Active,
                    CreatedBy = Environment.UserName,
                    Note = o.Get("--note"),
                };
                var added = store.Add(rule);
                Console.WriteLine($"เพิ่มคำแก้ #{added.Id}: {Describe(added)}" + (added.Status == RuleStatus.PendingApproval ? " (รออนุมัติ)" : ""));
                return 0;
            }
            case "list":
                foreach (var r in store.All()) Console.WriteLine($"#{r.Id,-4} {Describe(r)}  [{r.Scope}, {r.Status}, ใช้ {r.Uses} ครั้ง]");
                return 0;
            case "export": store.ExportJson(o.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException("file?")); Console.WriteLine("ส่งออกแล้ว"); return 0;
            case "import": Console.WriteLine($"นำเข้า {store.ImportJson(o.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException("file?"), by: Environment.UserName)} รายการ"); return 0;
            case "disable": store.SetStatus(long.Parse(o.Positional[1]), RuleStatus.Disabled, Environment.UserName); Console.WriteLine("ปิดแล้ว"); return 0;
            case "approve": store.SetStatus(long.Parse(o.Positional[1]), RuleStatus.Active, Environment.UserName, "approved"); Console.WriteLine("อนุมัติแล้ว"); return 0;
            case "history":
                foreach (var h in store.History(long.Parse(o.Positional[1]))) Console.WriteLine($"{h.At}  {h.Action}  {h.By}");
                return 0;
            case "check":
            {
                // Design doc 13: after a liblouis update, find braille rules the table now gets right by itself.
                var table = o.Get("--table") ?? "th-g1.utb";
                var engine = BrailleEngine.CreateDefault(new BrailleProfile { Table = table });
                int redundant = 0;
                foreach (var r in store.All().Where(r => r.Kind == RuleKind.Braille && r.AppliesTo(table)))
                {
                    var now = engine.TranslateWordRaw(r.Source);
                    var state = now == r.Result ? "ซ้ำซ้อน: ตารางให้ผลเดียวกันแล้ว ลบได้" : $"ยังจำเป็น (ตาราง: {now})";
                    if (now == r.Result) redundant++;
                    Console.WriteLine($"#{r.Id} {r.Source} → {r.Result}  {state}");
                }
                Console.WriteLine($"-- ซ้ำซ้อน {redundant} รายการ");
                return 0;
            }
            default: throw new ArgumentException($"Unknown rules command '{sub}'");
        }
    }

    static string Describe(CorrectionRule r) => r.Kind == RuleKind.Braille
        ? $"{r.Source} → {r.Result} (จุด {BrailleCells.ToDots(r.Result)}) [{r.Table}]"
        : $"{r.Source} → \"{r.Result}\" [{r.Table}]";

    static int Dots(Opts o)
    {
        var s = o.Positional.FirstOrDefault() ?? throw new ArgumentException("dots?");
        if (s.All(BrailleCells.IsCell)) Console.WriteLine(BrailleCells.ToDots(s));
        else Console.WriteLine(BrailleCells.FromDots(s));
        return 0;
    }

    static int Chord(Opts o)
    {
        foreach (var chord in o.Positional)
        {
            var c = BrailleCells.FromChord(chord);
            Console.WriteLine($"{chord} → {c}  {BrailleCells.Speak(c)}");
        }
        return 0;
    }

    /// <summary>Fills empty braille "cells" in a corpus from the current tables (unverified golden values).</summary>
    static int CorpusFill(Opts o)
    {
        var path = o.Positional.FirstOrDefault() ?? throw new ArgumentException("corpus file?");
        var corpus = JsonSerializer.Deserialize<ThaiBraille.Core.Corpus>(File.ReadAllText(path), ThaiBraille.Core.Corpus.Json)!;
        var seg = ThaiSegmenter.LoadDefault();
        int n = 0;
        foreach (var c in corpus.Braille.Where(c => string.IsNullOrEmpty(c.Cells)))
        {
            var e = new BrailleEngine(new BrailleProfile { Table = c.Table, CellsPerLine = 10_000, ParagraphIndent = 0 }, seg);
            c.Cells = CorpusRunner.Cells(e, c.Text); c.Verified = false; n++;
        }
        File.WriteAllText(path, JsonSerializer.Serialize(corpus, ThaiBraille.Core.Corpus.Json) + "\n");
        Console.WriteLine($"เติม golden {n} รายการ (verified=false)");
        return 0;
    }

    /// <summary>Runs the local JSON-RPC service for Word / Notepad++ / NVDA (design doc section 4).</summary>
    static int Serve(Opts o)
    {
        var rulesPath = o.Get("--rules-db") ?? CorrectionStore.DefaultUserPath();
        using var svc = new ThaiBraille.Core.Service.CoreService(ThaiSegmenter.LoadDefault(), rulesPath);
        if (o.Has("--stdio"))
        {
            svc.ServeStreamAsync(Console.OpenStandardInput(), Console.OpenStandardOutput()).GetAwaiter().GetResult();
            return 0;
        }
        var pipe = o.Get("--pipe") ?? ThaiBraille.Core.Service.CoreService.DefaultPipeName;
        Console.Error.WriteLine($"BrailleCore service on pipe '{pipe}' (rules: {rulesPath}). Ctrl+C to stop.");
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; svc.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"shutdown\"}"); };
        svc.ServePipeAsync(pipe, m => Console.Error.WriteLine(m)).GetAwaiter().GetResult();
        return 0;
    }

    static int Corpus(Opts o)
    {
        var path = o.Positional.FirstOrDefault() ?? throw new ArgumentException("corpus file?");
        var res = CorpusRunner.Run(path, o.Get("--table"));
        Console.WriteLine(res.Report);
        return res.Failures == 0 ? 0 : 1;
    }
}

/// <summary>Tiny option parser: --name value, --flag, -t value, positionals.</summary>
sealed class Opts
{
    private readonly Dictionary<string, string?> _named = new();
    public List<string> Positional { get; } = new();
    private static readonly HashSet<string> Flags = new() { "--space-words", "--review-marks", "--markdown", "--stdio", "--force-ocr", "--offline", "--ocr", "--clear", "--running-head-first-page", "--no-source", "--misses", "--cover", "--contents", "--restart-numbers" };

    public static Opts Parse(string[] a)
    {
        var o = new Opts();
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i].StartsWith('-') && a[i].Length > 1 && !a[i].Skip(1).All(char.IsDigit))
            {
                if (Flags.Contains(a[i]) || i + 1 >= a.Length) o._named[a[i]] = null;
                else o._named[a[i]] = a[++i];
            }
            else o.Positional.Add(a[i]);
        }
        return o;
    }
    public string? Get(string k) => _named.TryGetValue(k, out var v) ? v : null;
    public bool Has(string k) => _named.ContainsKey(k);
    public int Int(string k, int def) => Get(k) is string s ? int.Parse(s) : def;
}
