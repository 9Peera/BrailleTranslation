using System.Text;
using ThaiBraille.Core.Import.Pdf;
using ThaiBraille.Core.Text;

namespace ThaiBraille.Core.Import;

/// <summary>
/// One entry point for every input: text, Markdown, HTML, EPUB, DAISY 2.02/3 (folder, zip, ncc.html or .opf),
/// DTBook XML, Word .docx, PDF (text layer; OCR for scanned pages) and images (OCR).
/// </summary>
public static class DocumentImporter
{
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp", ".gif", ".webp", ".jp2" };
    public static readonly string[] Extensions = { ".txt", ".md", ".markdown", ".html", ".htm", ".xhtml", ".epub", ".docx", ".pdf", ".xml", ".opf", ".zip" };

    public static bool CanImport(string path)
    {
        if (Directory.Exists(path)) return true;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Extensions.Contains(ext) || ImageExtensions.Contains(ext);
    }

    public static ImportedDocument Import(string path, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        var name = Path.GetFileNameWithoutExtension(path.TrimEnd('/', '\\'));
        var ext = Path.GetExtension(path).ToLowerInvariant();
        ImportedDocument doc;
        if (Directory.Exists(path))
        {
            using var pkg = Package.Open(path);
            if (!DaisyImporter.IsDaisy(pkg)) throw new InvalidDataException("โฟลเดอร์นี้ไม่ใช่หนังสือ DAISY (ไม่พบ ncc.html หรือ .opf)");
            doc = DaisyImporter.Import(pkg, name);
        }
        else if (Path.GetFileName(path).Equals("ncc.html", StringComparison.OrdinalIgnoreCase) || ext == ".opf")
        {
            using var pkg = Package.Open(Path.GetDirectoryName(Path.GetFullPath(path))!);
            doc = DaisyImporter.Import(pkg, name);
        }
        else
        {
            switch (ext)
            {
                case ".epub": { using var pkg = Package.Open(path); doc = EpubImporter.Import(pkg, name); break; }
                case ".docx": { using var pkg = Package.Open(path); doc = DocxImporter.Import(pkg, name); break; }
                case ".zip":
                {
                    using var pkg = Package.Open(path);
                    if (pkg.Find("META-INF/container.xml") != null) doc = EpubImporter.Import(pkg, name);
                    else if (DaisyImporter.IsDaisy(pkg)) doc = DaisyImporter.Import(pkg, name);
                    else throw new InvalidDataException("ไฟล์ zip นี้ไม่ใช่หนังสือ DAISY หรือ EPUB");
                    break;
                }
                case ".html": case ".htm": case ".xhtml": case ".xml":
                {
                    var (title, text) = HtmlText.Convert(HtmlText.Decode(File.ReadAllBytes(path)), name);
                    doc = new ImportedDocument { Format = ext == ".xml" ? "DTBook" : "HTML", Title = title, Text = text };
                    break;
                }
                case ".pdf": doc = ImportPdf(path, name, options); break;
                case ".md": case ".markdown":
                    doc = new ImportedDocument { Format = "Markdown", Title = name, Text = PlainText(File.ReadAllBytes(path)) };
                    break;
                default:
                    if (ImageExtensions.Contains(ext)) { doc = ImportImage(path, name, ext, options); break; }
                    doc = new ImportedDocument { Format = "Text", Title = name, Text = PlainText(File.ReadAllBytes(path)) };
                    break;
            }
        }
        doc.Text = ThaiNormalizer.Normalize(doc.Text).Text.Replace("​", "");
        if (string.IsNullOrWhiteSpace(doc.Title)) doc.Title = name;
        if (doc.Text.Trim().Length == 0 && doc.Warnings.Count == 0) doc.Warnings.Add("ไม่พบข้อความในไฟล์นี้");
        return doc;
    }

    private static readonly Lazy<ThaiRepair> Repairer = new(() => new ThaiRepair(ThaiBraille.Core.Segmentation.ThaiSegmenter.LoadDefault()));

    /// <summary>OCR and PDF text: fixes Thai spaces and floating marks (see ThaiRepair).</summary>
    private static string Repair(string text, ImportedDocument doc, ImportOptions o)
    {
        if (!o.RepairThai || text.Length == 0) return text;
        var r = Repairer.Value.Repair(text, singleSpacesUncertain: false, keepUncertainAtWordBoundary: false);
        doc.SpacesRemoved += r.SpacesRemoved; doc.MarksMoved += r.MarksMoved; doc.MarksDropped += r.MarksDropped;
        return r.Text;
    }

    private static string PlainText(byte[] bytes) => HtmlText.Decode(bytes).Replace("\r\n", "\n").Replace('\r', '\n');

    private static string Mime(string ext) => ext switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".tif" or ".tiff" => "image/tiff", ".bmp" => "image/bmp", ".gif" => "image/gif",
        ".webp" => "image/webp", ".jp2" => "image/jp2", _ => "image/png",
    };

    private static ImportedDocument ImportImage(string path, string name, string ext, ImportOptions o)
    {
        var doc = new ImportedDocument { Format = "Image", Title = name, PageCount = 1 };
        if (o.Ocr == null) { doc.Warnings.Add("ไฟล์ภาพต้องใช้ OCR — เลือกเครื่องมือ OCR ในหน้าตั้งค่า"); doc.UnreadPages.Add(1); return doc; }
        o.Progress?.Invoke("OCR: " + Path.GetFileName(path));
        doc.Text = Repair(o.Ocr.Recognize(File.ReadAllBytes(path), Mime(ext), o.Cancel), doc, o);
        doc.OcrPages.Add(1);
        doc.Format = "Image (OCR: " + o.Ocr.Name + ")";
        return doc;
    }

    private static ImportedDocument ImportPdf(string path, string name, ImportOptions o)
    {
        var pdf = new PdfDocument(File.ReadAllBytes(path));
        var doc = new ImportedDocument { Format = "PDF", Title = pdf.Title is { Length: > 0 } t ? t : name };
        if (pdf.Encrypted) doc.Warnings.Add("PDF นี้เข้ารหัสไว้ — ข้อความอาจอ่านไม่ได้ ถ้าผลไม่ถูกต้องให้บันทึกเป็น PDF ใหม่โดยไม่ใส่รหัส หรือใช้ OCR");
        var pages = pdf.Pages();
        doc.PageCount = pages.Count;
        var sb = new StringBuilder();
        foreach (var page in pages)
        {
            o.Cancel.ThrowIfCancellationRequested();
            o.Progress?.Invoke($"หน้า {page.Number}/{pages.Count}");
            var reader = new PdfPageReader(pdf);
            string text;
            try { reader.Read(page); text = PdfLayout.Paragraphs(reader.Runs); }
            catch (Exception ex) { text = ""; doc.Warnings.Add($"หน้า {page.Number}: {ex.Message}"); }
            bool needOcr = o.ForceOcr || PdfLayout.LooksGarbled(text);
            if (needOcr && reader.Images.Count > 0)
            {
                if (o.Ocr == null)
                {
                    if (text.Trim().Length == 0) doc.UnreadPages.Add(page.Number);
                }
                else
                {
                    var img = reader.Images.OrderByDescending(i => i.Area).First();
                    var picture = PdfImages.Extract(img.Stream, pdf, out var problem);
                    if (picture == null) { doc.Warnings.Add($"หน้า {page.Number}: {problem}"); doc.UnreadPages.Add(page.Number); }
                    else
                    {
                        try
                        {
                            o.Progress?.Invoke($"OCR หน้า {page.Number}/{pages.Count}");
                            text = o.Ocr.Recognize(picture.Data, picture.Mime, o.Cancel);
                            doc.OcrPages.Add(page.Number);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            doc.Warnings.Add($"หน้า {page.Number}: OCR ไม่สำเร็จ — {ex.Message}");
                            doc.UnreadPages.Add(page.Number);
                        }
                    }
                }
            }
            else if (needOcr && text.Trim().Length > 0)
                doc.Warnings.Add($"หน้า {page.Number}: ข้อความในไฟล์อาจผิดเพี้ยน (ฟอนต์ไม่มีข้อมูล Unicode)");
            text = Repair(text, doc, o);
            if (text.Trim().Length > 0) sb.Append(text.Trim()).Append('\n');
        }
        if (doc.UnreadPages.Count > 0 && o.Ocr == null)
            doc.Warnings.Add($"มี {doc.UnreadPages.Count} หน้าที่เป็นภาพสแกน (หน้า {string.Join(", ", doc.UnreadPages.Take(10))}{(doc.UnreadPages.Count > 10 ? "…" : "")}) — เปิด OCR ในหน้าตั้งค่าเพื่ออ่านหน้าเหล่านี้");
        if (doc.OcrPages.Count > 0) doc.Format = $"PDF (OCR {doc.OcrPages.Count} หน้า: {o.Ocr!.Name})";
        doc.Text = sb.ToString().TrimEnd('\n');
        return doc;
    }
}
