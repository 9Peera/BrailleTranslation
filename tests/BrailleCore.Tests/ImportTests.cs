using System.IO.Compression;
using System.Net;
using System.Text;
using ThaiBraille.Core.Import;
using ThaiBraille.Core.Import.Ocr;
using ThaiBraille.Core.Import.Pdf;

/// <summary>Document import: HTML, EPUB, DAISY 2.02/3, DOCX, PDF (text, ActualText, scanned pages), OCR engines.</summary>
static class ImportTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "import", name);

    // The paragraphs every sample fixture contains (made with LibreOffice from sample.html).
    const string P1 = "อักษรเบรลล์เป็นระบบการเขียนสำหรับผู้พิการทางการเห็น ประดิษฐ์โดยหลุยส์ เบรลล์ ชาวฝรั่งเศส";
    const string P2 = "ในประเทศไทย อักษรเบรลล์ไทยพัฒนาขึ้นโดยเจนีวีฟ คอลฟิลด์ เมื่อ พ.ศ. 2482 และใช้กันอย่างแพร่หลายในโรงเรียนสอนคนตาบอด";

    static string Temp(string name)
    {
        var d = Path.Combine(Path.GetTempPath(), "tbs-import-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return Path.Combine(d, name);
    }

    static void Zip(string path, params (string Name, string Text)[] files)
    {
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (n, txt) in files)
        {
            var e = z.CreateEntry(n, n == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(txt);
        }
    }

    static void ExpectSample(ImportedDocument d, bool headings = true)
    {
        var lines = d.Text.Split('\n');
        T.True(lines.Contains(P1), "paragraph 1 in\n" + d.Text);
        T.True(lines.Contains(P2), "paragraph 2 in\n" + d.Text);
        T.True(lines.Contains("The quick brown fox jumps over the lazy dog."), "English paragraph");
        if (headings)
        {
            T.True(lines.Any(l => l.StartsWith("#") && l.EndsWith(" อักษรเบรลล์ไทย")), "title heading in\n" + d.Text);
            T.True(lines.Any(l => l.StartsWith("#") && l.EndsWith(" ประวัติ")), "section heading");
        }
    }

    public static void Run(T t)
    {
        t.Test("problem report: description required, secrets left out, links filled in, errors attached, file saved", () =>
        {
            var home = Path.Combine(Path.GetTempPath(), "tbs-rep-" + Guid.NewGuid().ToString("N"));
            var old = Environment.GetEnvironmentVariable("TBS_HOME");
            Environment.SetEnvironmentVariable("TBS_HOME", home);
            try
            {
                T.Throws(() => ThaiBraille.Core.Diagnostics.ProblemReport.Build("  ", null, null, null, null, null, null));
                ThaiBraille.Core.Diagnostics.ErrorLog.Write("test", "พังตอนแปล", new InvalidOperationException("boom"));
                var settings = new System.Text.Json.Nodes.JsonObject { ["Table"] = "th-g1.utb", ["OcrApiKey"] = "sk-secret", ["Token"] = "t" };
                var r = ThaiBraille.Core.Diagnostics.ProblemReport.Build("แปลคำว่า ก ผิด\nบรรทัดสอง", "081-xxx", "Word 16", settings, "กขค", "⠁⠃", "th-g1.utb");
                T.True(r.Subject.Contains("แปลคำว่า ก ผิด") && !r.Subject.Contains("บรรทัดสอง"), r.Subject);
                T.True(r.Body.Contains("Table = th-g1.utb") && !r.Body.Contains("sk-secret") && !r.Body.Contains("Token"), "no secrets");
                T.True(r.Body.Contains("081-xxx") && r.Body.Contains("กขค") && r.Body.Contains("⠁⠃") && r.Body.Contains("boom"), "contents");
                T.True(r.MailTo.StartsWith("mailto:9peera@gmail.com?subject=") && r.Gmail.StartsWith("https://mail.google.com/mail/?view=cm") &&
                       r.GitHub.StartsWith("https://github.com/9Peera/BrailleTranslation/issues/new?"), "links");
                T.True(File.Exists(r.File) && File.ReadAllText(r.File).Contains("กขค"), "saved");
                var big = ThaiBraille.Core.Diagnostics.ProblemReport.Build("ยาว", null, null, null, new string('ก', 5000), null, null);
                T.True(Uri.UnescapeDataString(big.MailTo).Contains("Ctrl+V") && big.MailTo.Length < 20000, "long reports are cut in links");
            }
            finally { Environment.SetEnvironmentVariable("TBS_HOME", old); try { Directory.Delete(home, true); } catch { } }
        });

        t.Test("Typhoon API key: saved once, found by every program, test reports a missing key", () =>
        {
            var home = Path.Combine(Path.GetTempPath(), "tbs-key-" + Guid.NewGuid().ToString("N"));
            var oldHome = Environment.GetEnvironmentVariable("TBS_OCR_HOME");
            var oldEnv = Environment.GetEnvironmentVariable("TYPHOON_API_KEY");
            var oldEnv2 = Environment.GetEnvironmentVariable("TYPHOON_OCR_API_KEY");
            Environment.SetEnvironmentVariable("TBS_OCR_HOME", home);
            Environment.SetEnvironmentVariable("TYPHOON_API_KEY", null);
            Environment.SetEnvironmentVariable("TYPHOON_OCR_API_KEY", null);
            try
            {
                if (!OperatingSystem.IsWindows())   // Windows uses the user's registry; not touched in tests
                {
                    T.Eq("", ThaiBraille.Core.Import.Ocr.TyphoonOcr.ResolveKey(null));
                    var (ok, msg, _) = ThaiBraille.Core.Import.Ocr.OcrUpdater.TestTyphoon(null, null, null);
                    T.True(!ok && msg.Contains("API key"), msg);
                    ThaiBraille.Core.Import.Ocr.SecretStore.SaveTyphoonKey("  sk-test-123 ");
                    T.Eq("sk-test-123", ThaiBraille.Core.Import.Ocr.TyphoonOcr.ResolveKey(null));
                    T.Eq("explicit", ThaiBraille.Core.Import.Ocr.TyphoonOcr.ResolveKey("explicit"));
                    Environment.SetEnvironmentVariable("TYPHOON_API_KEY", "from-env");
                    T.Eq("from-env", ThaiBraille.Core.Import.Ocr.TyphoonOcr.ResolveKey(null));
                    Environment.SetEnvironmentVariable("TYPHOON_API_KEY", null);
                    ThaiBraille.Core.Import.Ocr.SecretStore.SaveTyphoonKey("");
                    T.True(!ThaiBraille.Core.Import.Ocr.SecretStore.HasTyphoonKey, "key cleared");
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("TBS_OCR_HOME", oldHome);
                Environment.SetEnvironmentVariable("TYPHOON_API_KEY", oldEnv);
                Environment.SetEnvironmentVariable("TYPHOON_OCR_API_KEY", oldEnv2);
                try { Directory.Delete(home, true); } catch { }
            }
        });

        t.Test("import HTML: headings, paragraphs, skipped script/nav/page numbers, alt text, TIS-620", () =>
        {
            ExpectSample(DocumentImporter.Import(Fixture("sample.html")));
            var (title, text) = HtmlText.Convert("<html><head><title>T</title><script>x()</script></head><body><nav>เมนู</nav>" +
                "<h2>หัว&nbsp;ข้อ</h2><p>ก<b>ข</b>ค &amp; ง<br>บรรทัดใหม่</p><span epub:type=\"pagebreak\">12</span>" +
                "<table><tr><td>ช่อง1</td><td>ช่อง2</td></tr></table><img alt=\"แผนที่\" src=x.png></body></html>");
            T.Eq("T", title);
            T.Eq("## หัว ข้อ\nกขค & ง\nบรรทัดใหม่\nช่อง1 ช่อง2\n[ภาพ: แผนที่]", text);
            var tis = Encoding.ASCII.GetBytes("<meta charset=\"tis-620\"><p>").Concat(new byte[] { 0xA1, 0xD2, 0xC3 }).Concat(Encoding.ASCII.GetBytes("</p>")).ToArray();
            T.Eq("การ", HtmlText.Convert(HtmlText.Decode(tis)).Text);
        });

        t.Test("import DOCX (Word headings by style)", () =>
        {
            var d = DocumentImporter.Import(Fixture("sample.docx"));
            T.Eq("DOCX", d.Format);
            ExpectSample(d);
        });

        t.Test("import EPUB: spine order, headings from <h1> or from CSS sizes (LibreOffice)", () =>
        {
            ExpectSample(DocumentImporter.Import(Fixture("sample.epub")));
            var path = Temp("book.epub");
            Zip(path,
                ("mimetype", "application/epub+zip"),
                ("META-INF/container.xml", "<container><rootfiles><rootfile full-path=\"OEBPS/content.opf\"/></rootfiles></container>"),
                ("OEBPS/content.opf", "<package xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><metadata><dc:title>หนังสือ</dc:title></metadata>" +
                    "<manifest><item id=\"a\" href=\"text/b.xhtml\" media-type=\"application/xhtml+xml\"/><item id=\"b\" href=\"text/a%20one.xhtml\" media-type=\"application/xhtml+xml\"/>" +
                    "<item id=\"n\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\"/></manifest>" +
                    "<spine><itemref idref=\"b\"/><itemref idref=\"a\"/><itemref idref=\"n\" linear=\"no\"/></spine></package>"),
                ("OEBPS/text/a one.xhtml", "<html><body><h1>บทที่ 1</h1><p>หนึ่ง</p></body></html>"),
                ("OEBPS/text/b.xhtml", "<html><body><h2>บทที่ 2</h2><p>สอง</p></body></html>"),
                ("OEBPS/nav.xhtml", "<html><body><nav><ol><li>สารบัญ</li></ol></nav><p>ไม่ควรมี</p></body></html>"));
            var e = DocumentImporter.Import(path);
            T.Eq("หนังสือ", e.Title);
            T.Eq("# บทที่ 1\nหนึ่ง\n## บทที่ 2\nสอง", e.Text);
        });

        t.Test("import DAISY 2.02 (folder, ncc.html and zip) and audio-only books", () =>
        {
            var ncc = Temp("ncc.html");
            var dir = Path.GetDirectoryName(ncc)!;
            File.WriteAllText(ncc, "<html><head><title>นิทาน</title></head><body><h1><a href=\"s1.smil#t1\">นิทาน</a></h1><h2><a href=\"s2.smil#t2\">ตอนที่ 2</a></h2></body></html>");
            File.WriteAllText(Path.Combine(dir, "s1.smil"), "<smil><body><seq><par><text src=\"book.html#h1\"/><audio src=\"a.mp3\"/></par></seq></body></smil>");
            File.WriteAllText(Path.Combine(dir, "s2.smil"), "<smil><body><seq><par><text src=\"book.html#h2\"/></par></seq></body></smil>");
            File.WriteAllText(Path.Combine(dir, "book.html"), "<html><body><h1 id=\"h1\">นิทาน</h1><p>กาลครั้งหนึ่ง</p><h2 id=\"h2\">ตอนที่ 2</h2><p>จบ</p></body></html>");
            const string expect = "# นิทาน\nกาลครั้งหนึ่ง\n## ตอนที่ 2\nจบ";
            foreach (var input in new[] { dir, ncc })
            {
                var d = DocumentImporter.Import(input);
                T.Eq("DAISY 2.02", d.Format); T.Eq("นิทาน", d.Title); T.Eq(expect, d.Text);
            }
            var zip = Temp("daisy.zip");
            ZipFile.CreateFromDirectory(dir, zip);
            T.Eq(expect, DocumentImporter.Import(zip).Text);
            File.Delete(Path.Combine(dir, "book.html"));
            var audio = DocumentImporter.Import(dir);
            T.True(audio.Warnings.Any(w => w.Contains("เสียงอย่างเดียว")), "audio-only warning");
            T.Eq("# นิทาน\n## ตอนที่ 2", audio.Text);
        });

        t.Test("import DAISY 3 (OPF + DTBook): levels, hd, page numbers left out", () =>
        {
            var opf = Temp("book.opf");
            var dir = Path.GetDirectoryName(opf)!;
            File.WriteAllText(opf, "<package><metadata><dc-metadata><dc:Title xmlns:dc=\"http://purl.org/dc/elements/1.1/\">วิทยาศาสตร์</dc:Title></dc-metadata></metadata>" +
                "<manifest><item id=\"x\" href=\"book.xml\" media-type=\"application/x-dtbook+xml\"/></manifest></package>");
            File.WriteAllText(Path.Combine(dir, "book.xml"), "<?xml version=\"1.0\"?><dtbook xmlns=\"http://www.daisy.org/z3986/2005/dtbook/\"><book>" +
                "<frontmatter><doctitle>วิทยาศาสตร์</doctitle><docauthor>ครู</docauthor></frontmatter><bodymatter><level1><h1>บทที่ 1</h1><pagenum>5</pagenum>" +
                "<p>น้ำเดือดที่ 100 องศา</p><level2><hd>หัวข้อย่อย</hd><list><li>หนึ่ง</li><li>สอง</li></list></level2></level1></bodymatter></book></dtbook>");
            var d = DocumentImporter.Import(dir);
            T.Eq("DAISY 3", d.Format); T.Eq("วิทยาศาสตร์", d.Title);
            T.Eq("# วิทยาศาสตร์\nครู\n# บทที่ 1\nน้ำเดือดที่ 100 องศา\n### หัวข้อย่อย\nหนึ่ง\nสอง", d.Text);
            T.Eq(d.Text, DocumentImporter.Import(opf).Text);
        });

        t.Test("import PDF text layer (LibreOffice, Thai clusters via ActualText, headings by size)", () =>
        {
            var d = DocumentImporter.Import(Fixture("sample.pdf"));
            T.Eq(1, d.PageCount);
            T.Eq("ทดสอบการนำเข้า", d.Title);
            ExpectSample(d);
        });

        t.Test("PDF primitives: filters, CMap ranges, object scan", () =>
        {
            T.Eq("Man ", Encoding.ASCII.GetString(PdfFilters.Ascii85(Encoding.ASCII.GetBytes("9jqo^~>"))));
            T.Eq("AB", Encoding.ASCII.GetString(PdfFilters.AsciiHex(Encoding.ASCII.GetBytes("41 42>"))));
            T.Eq("aaab", Encoding.ASCII.GetString(PdfFilters.RunLength(new byte[] { 254, (byte)'a', 0, (byte)'b', 128 })));
            var cmap = CMap.Parse(Encoding.ASCII.GetBytes("1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
                "2 beginbfchar <0003> <0E01> <0004> <0E220E48> endbfchar\n1 beginbfrange <0010> <0012> <0E2D> endbfrange\n" +
                "1 beginbfrange <0020> <0021> [<0041> <0042>] endbfrange"));
            T.Eq("ก", cmap.ToText[(2, 3)]); T.Eq("ย่", cmap.ToText[(2, 4)]);
            T.Eq("ฯ", cmap.ToText[(2, 0x12)]); T.Eq("B", cmap.ToText[(2, 0x21)]);
            T.Eq(2, cmap.CodeLength(new byte[] { 0, 3 }, 0, 1));
            // a hand-made PDF with a broken xref: objects are still found
            var pdf = "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
                "3 0 obj<</Type/Page/Parent 2 0 R/Resources<</Font<</F1 4 0 R>>>>/Contents 5 0 R>>endobj\n" +
                "4 0 obj<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>endobj\n" +
                "5 0 obj<</Length 44>>stream\nBT /F1 12 Tf 72 700 Td (Hello \\(PDF\\)) Tj ET\nendstream endobj\n" +
                "xref\n0 1\n0000000000 65535 f \ntrailer<</Root 1 0 R/Size 9>>\nstartxref\n999999\n%%EOF";
            var path = Temp("tiny.pdf"); File.WriteAllText(path, pdf, Encoding.Latin1);
            T.Eq("Hello (PDF)", DocumentImporter.Import(path).Text);
        });

        t.Test("scanned PDFs: page pictures come out as JPEG, PNG or CCITT TIFF; reported without OCR", () =>
        {
            foreach (var (file, mime) in new[] { ("scan-jpeg.pdf", "image/jpeg"), ("scan-flate.pdf", "image/png"), ("scan-g4.pdf", "image/tiff") })
            {
                var doc = new PdfDocument(File.ReadAllBytes(Fixture(file)));
                var page = doc.Pages()[0];
                var r = new PdfPageReader(doc); r.Read(page);
                T.True(PdfLayout.LooksGarbled(PdfLayout.Paragraphs(r.Runs)), file + " has no text layer");
                var img = PdfImages.Extract(r.Images.OrderByDescending(i => i.Area).First().Stream, doc, out var problem);
                T.True(img != null, file + ": " + problem);
                T.Eq(mime, img!.Mime, file);
                T.True(img.Width > 1000 && img.Height > 1000, file + " size");
                if (mime == "image/png") T.Eq(0x89, (int)img.Data[0]);
                if (mime == "image/jpeg") T.Eq(0xFF, (int)img.Data[0]);
                if (mime == "image/tiff") T.Eq((byte)'I', img.Data[0]);
                var none = DocumentImporter.Import(Fixture(file));
                T.Eq(1, none.UnreadPages.Count);
                T.True(none.Warnings.Any(w => w.Contains("OCR")), "asks for OCR");
            }
        });

        t.Test("OCR with a fake engine fills scanned pages; force-OCR replaces a text layer", () =>
        {
            var fake = new FakeOcr("# หน้าสแกน\nข้อความจาก OCR");
            var d = DocumentImporter.Import(Fixture("scan-g4.pdf"), new ImportOptions { Ocr = fake });
            T.Eq("# หน้าสแกน\nข้อความจาก OCR", d.Text); T.Eq(1, d.OcrPages.Count); T.Eq("image/tiff", fake.LastMime);
            var forced = DocumentImporter.Import(Fixture("sample.pdf"), new ImportOptions { Ocr = fake, ForceOcr = true });
            T.Eq(0, forced.OcrPages.Count);   // the text page has no picture to read, so its text stays
            ExpectSample(forced);
            var img = DocumentImporter.Import(Fixture("scan-jpeg.pdf"), new ImportOptions { Ocr = fake });
            T.Eq("image/jpeg", fake.LastMime); T.Eq(1, img.OcrPages.Count);
        });

        t.Test("Typhoon OCR client: OpenAI-compatible request with the v1.5 prompt; Markdown cleaned", () =>
        {
            var listener = new HttpListener();
            int port = 0;
            for (int p = 18700; p < 18800 && port == 0; p++)
            {
                try { listener = new HttpListener(); listener.Prefixes.Add($"http://127.0.0.1:{p}/"); listener.Start(); port = p; } catch { }
            }
            T.True(port > 0, "local port");
            string? body = null, auth = null;
            var server = Task.Run(() =>
            {
                var ctx = listener.GetContext();
                using (var r = new StreamReader(ctx.Request.InputStream)) body = r.ReadToEnd();
                auth = ctx.Request.Headers["Authorization"];
                var reply = "{\"choices\":[{\"message\":{\"content\":\"# บทนำ\\n\\nย่อหน้า **หนึ่ง** ต่อ\\nบรรทัด\\n\\n<figure>แผนภาพวงจร</figure>\\n\\n<table><tr><td>ก</td><td>ข</td></tr></table>\\n\\n- รายการ\\n\\n<page_number>3</page_number>\"}}]}";
                var bytes = Encoding.UTF8.GetBytes(reply);
                ctx.Response.ContentType = "application/json";
                ctx.Response.OutputStream.Write(bytes);
                ctx.Response.Close();
            });
            var ocr = new TyphoonOcr($"http://127.0.0.1:{port}/v1", "typhoon-ocr", "test-key");
            var text = ocr.Recognize(new byte[] { 1, 2, 3 }, "image/png", CancellationToken.None);
            server.Wait(5000);
            listener.Stop();
            T.Eq("# บทนำ\nย่อหน้า หนึ่ง ต่อบรรทัด\n[ภาพ: แผนภาพวงจร]\nก ข\nรายการ", text);
            T.True(body!.Contains("\"model\":\"typhoon-ocr\"") && body.Contains("data:image/png;base64,AQID") && body.Contains("Extract all text from the image.")
                && body.Contains("Describe in Thai") && !body.Contains("{figure_language}"), "request body");
            T.Eq("Bearer test-key", auth);
            T.Throws(() => new TyphoonOcr(null, null, ""));   // the public API needs a key
        });

        t.Test("Tesseract output cleanup: stray mark lines dropped, paragraphs joined", () =>
        {
            var raw = "อักษรเบรลล์ไทย\n\na    6 |   a  ๐  ew vA   4\nอักษรเบรลล์เป็นระบบการเขียน  ประดิษฐ์โดย\nหลุยส์ เบรลล์\n\nThe quick\nbrown fox\n";
            T.Eq("อักษรเบรลล์ไทย\nอักษรเบรลล์เป็นระบบการเขียน ประดิษฐ์โดยหลุยส์ เบรลล์\nThe quick brown fox", OcrText.FromPlainLines(OcrText.CleanTesseract(raw)));
        });

        t.Test("Tesseract TSV: spaces from box gaps, stray-mark rows and specks dropped, lines joined", () =>
        {
            var rows = new List<string> { "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext" };
            void Line(int block, int line, params (string Text, int Left, int Width, int Height)[] boxes)
            {
                int n = 1;
                foreach (var b in boxes) rows.Add($"5\t1\t{block}\t1\t{line}\t{n++}\t{b.Left}\t100\t{b.Width}\t{b.Height}\t95\t{b.Text}");
            }
            // ไทย อักษร: gap 16/20 = 0.8 → space; การ|เห็น 8/20 → none; เห็น|ประ 10/20 = 0.5 → uncertain (joined later)
            Line(1, 1, ("ไท", 0, 30, 20), ("ย", 32, 14, 20), ("อั", 62, 20, 20), ("กษร", 84, 40, 20), ("การ", 132, 40, 20), ("เห็น", 180, 40, 20));
            Line(1, 2, ("ประ", 0, 40, 20), ("ดิษฐ์", 44, 50, 20), ("A", 110, 10, 20), ("B", 130, 10, 20));
            Line(2, 1, ("่", 10, 8, 6), ("ี", 40, 8, 6), ("้", 80, 8, 6));            // stray marks read as a row
            Line(3, 1, ("6", 0, 8, 9), ("๑", 300, 8, 9));                             // specks
            Line(4, 1, ("จบ", 0, 30, 20), (".", 31, 4, 4));
            var text = OcrText.FromTesseractTsv(string.Join("\n", rows));
            T.Eq("ไทย\u2002อักษรการเห็นประดิษฐ์ A B\nจบ.", text);
        });

        var tesseract = TesseractOcr.Find();
        bool hasThai = false;
        if (tesseract != null)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(tesseract, "--list-langs") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using var p = System.Diagnostics.Process.Start(psi)!;
                hasThai = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Split('\n').Any(l => l.Trim() == "tha");
                p.WaitForExit();
            }
            catch { }
        }
        if (hasThai)
            t.Test("Tesseract OCR (tha+eng) reads the scanned fixtures", () =>
            {
                foreach (var f in new[] { "scan-jpeg.pdf", "scan-flate.pdf", "scan-g4.pdf" })
                {
                    var d = DocumentImporter.Import(Fixture(f), new ImportOptions { Ocr = new TesseractOcr(tesseract) });
                    T.Eq(1, d.OcrPages.Count);
                    T.True(d.Text.Contains("อักษรเบรลล์") && d.Text.Contains("โรงเรียน") && d.Text.Contains("quick brown fox"), f + ":\n" + d.Text);
                }
            });
        else Console.WriteLine("  - Tesseract with Thai not installed: OCR test skipped");
    }

    sealed class FakeOcr : IOcrEngine
    {
        private readonly string _text;
        public string? LastMime;
        public FakeOcr(string text) { _text = text; }
        public string Name => "fake";
        public string Recognize(byte[] image, string mime, CancellationToken cancel) { LastMime = mime; T.True(image.Length > 100, "image bytes"); return _text; }
    }
}
