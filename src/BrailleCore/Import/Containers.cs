using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ThaiBraille.Core.Import;

/// <summary>A folder or a zip file seen as a set of files by relative path (EPUB, DAISY zip, DOCX).</summary>
public sealed class Package : IDisposable
{
    private readonly ZipArchive? _zip;
    private readonly string? _dir;

    private Package(ZipArchive? zip, string? dir) { _zip = zip; _dir = dir; }

    public static Package Open(string path)
    {
        if (Directory.Exists(path)) return new Package(null, Path.GetFullPath(path));
        return new Package(ZipFile.OpenRead(path), null);
    }

    public IEnumerable<string> Files =>
        _zip != null ? _zip.Entries.Where(e => !e.FullName.EndsWith('/')).Select(e => e.FullName.Replace('\\', '/'))
                     : Directory.EnumerateFiles(_dir!, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_dir!, f).Replace('\\', '/'));

    public string? Find(string relative)
    {
        relative = Normalize(relative);
        return Files.FirstOrDefault(f => string.Equals(f, relative, StringComparison.OrdinalIgnoreCase));
    }

    public byte[] Read(string relative)
    {
        var name = Find(relative) ?? throw new FileNotFoundException(relative);
        if (_zip != null)
        {
            using var s = _zip.Entries.First(e => e.FullName.Replace('\\', '/') == name).Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        return File.ReadAllBytes(Path.Combine(_dir!, name));
    }

    public XDocument Xml(string relative)
    {
        using var ms = new MemoryStream(Read(relative));
        return XDocument.Load(ms, LoadOptions.None);
    }

    /// <summary>Resolves an href relative to a file in the package ("../text/ch1.xhtml#p3" → "OEBPS/text/ch1.xhtml").</summary>
    public static string Resolve(string baseFile, string href)
    {
        href = Uri.UnescapeDataString(href.Split('#')[0]);
        var dir = baseFile.Contains('/') ? baseFile.Substring(0, baseFile.LastIndexOf('/') + 1) : "";
        return Normalize(dir + href);
    }

    public static string Normalize(string p)
    {
        var parts = new List<string>();
        foreach (var part in p.Replace('\\', '/').Split('/'))
        {
            if (part == "" || part == ".") continue;
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return string.Join("/", parts);
    }

    public void Dispose() { _zip?.Dispose(); }
}

public static class EpubImporter
{
    public static ImportedDocument Import(Package pkg, string fallbackTitle)
    {
        var doc = new ImportedDocument { Format = "EPUB" };
        var container = pkg.Xml("META-INF/container.xml");
        var opfPath = container.Descendants().First(e => e.Name.LocalName == "rootfile").Attribute("full-path")!.Value;
        opfPath = Package.Normalize(opfPath);
        var opf = pkg.Xml(opfPath);
        doc.Title = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim() ?? fallbackTitle;
        var manifest = opf.Descendants().Where(e => e.Name.LocalName == "item")
            .ToDictionary(e => (string)e.Attribute("id")!, e => (Href: (string)e.Attribute("href")!, Type: (string?)e.Attribute("media-type") ?? ""));
        var sizes = new Dictionary<string, double>();
        foreach (var css in manifest.Values.Where(m => m.Type == "text/css"))
        {
            var f = Package.Resolve(opfPath, css.Href);
            if (pkg.Find(f) != null) foreach (var kv in Css.ClassSizes(Encoding.UTF8.GetString(pkg.Read(f)))) sizes[kv.Key] = kv.Value;
        }
        var tb = new StringBuilder();
        var sb = tb;
        foreach (var itemref in opf.Descendants().Where(e => e.Name.LocalName == "itemref"))
        {
            if ((string?)itemref.Attribute("linear") == "no") continue;
            if (!manifest.TryGetValue((string)itemref.Attribute("idref")!, out var item)) continue;
            if (!item.Type.Contains("html") && !item.Type.Contains("dtbook")) continue;
            var file = Package.Resolve(opfPath, item.Href);
            if (pkg.Find(file) is null) { doc.Warnings.Add("ไม่พบไฟล์ " + file); continue; }
            var (_, text) = HtmlText.Convert(HtmlText.Decode(pkg.Read(file)), null, sizes.Count > 0 ? sizes : null);
            if (text.Length > 0) sb.Append(text).Append('\n');
        }
        doc.Text = sb.ToString().TrimEnd('\n');
        return doc;
    }
}

/// <summary>DAISY 2.02 (ncc.html + SMIL + HTML) and DAISY 3 / NISO Z39.86 (OPF + DTBook XML).</summary>
public static class DaisyImporter
{
    public static bool IsDaisy(Package pkg) =>
        pkg.Files.Any(f => f.EndsWith("ncc.html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".opf", StringComparison.OrdinalIgnoreCase));

    public static ImportedDocument Import(Package pkg, string fallbackTitle)
    {
        var ncc = pkg.Files.FirstOrDefault(f => f.EndsWith("ncc.html", StringComparison.OrdinalIgnoreCase));
        return ncc != null ? Daisy2(pkg, ncc, fallbackTitle) : Daisy3(pkg, fallbackTitle);
    }

    private static ImportedDocument Daisy2(Package pkg, string ncc, string fallbackTitle)
    {
        var doc = new ImportedDocument { Format = "DAISY 2.02" };
        var nccHtml = HtmlText.Decode(pkg.Read(ncc));
        var (title, nccText) = HtmlText.Convert(nccHtml, fallbackTitle);
        doc.Title = title;
        // Content order: SMIL files in the order the NCC links them, then the text files those SMILs point to.
        var contents = new List<string>();
        foreach (var href in Hrefs(nccHtml))
        {
            var smil = Package.Resolve(ncc, href);
            if (!smil.EndsWith(".smil", StringComparison.OrdinalIgnoreCase) || pkg.Find(smil) is null) continue;
            var smilText = Encoding.UTF8.GetString(pkg.Read(smil));
            foreach (var src in Srcs(smilText, "text"))
            {
                var file = Package.Resolve(smil, src);
                if (!contents.Contains(file, StringComparer.OrdinalIgnoreCase) && pkg.Find(file) != null) contents.Add(file);
            }
        }
        if (contents.Count == 0)
        {
            doc.Warnings.Add("หนังสือ DAISY เล่มนี้เป็นเสียงอย่างเดียว ไม่มีไฟล์ข้อความ — นำเข้าได้เฉพาะหัวข้อ");
            doc.Text = nccText;
            return doc;
        }
        var sb = new StringBuilder();
        foreach (var f in contents)
        {
            var (_, text) = HtmlText.Convert(HtmlText.Decode(pkg.Read(f)));
            if (text.Length > 0) sb.Append(text).Append('\n');
        }
        doc.Text = sb.ToString().TrimEnd('\n');
        return doc;
    }

    private static ImportedDocument Daisy3(Package pkg, string fallbackTitle)
    {
        var doc = new ImportedDocument { Format = "DAISY 3" };
        var opfPath = pkg.Files.First(f => f.EndsWith(".opf", StringComparison.OrdinalIgnoreCase));
        var opf = pkg.Xml(opfPath);
        doc.Title = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "Title" || e.Name.LocalName == "title")?.Value.Trim() ?? fallbackTitle;
        var books = opf.Descendants().Where(e => e.Name.LocalName == "item" && ((string?)e.Attribute("media-type") ?? "").Contains("dtbook"))
            .Select(e => Package.Resolve(opfPath, (string)e.Attribute("href")!)).ToList();
        if (books.Count == 0)
            books = pkg.Files.Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && Encoding.UTF8.GetString(pkg.Read(f)).Contains("<dtbook")).ToList();
        if (books.Count == 0) { doc.Warnings.Add("ไม่พบไฟล์ข้อความ DTBook — หนังสือเล่มนี้อาจเป็นเสียงอย่างเดียว"); return doc; }
        var sb = new StringBuilder();
        foreach (var b in books)
        {
            var (_, text) = HtmlText.Convert(HtmlText.Decode(pkg.Read(b)));
            if (text.Length > 0) sb.Append(text).Append('\n');
        }
        doc.Text = sb.ToString().TrimEnd('\n');
        return doc;
    }

    private static IEnumerable<string> Hrefs(string html)
    {
        int i = 0;
        while ((i = html.IndexOf("<a", i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int e = html.IndexOf('>', i);
            if (e < 0) yield break;
            var href = HtmlText.Attr(html.Substring(i, e - i), "href");
            if (!string.IsNullOrEmpty(href)) yield return href;
            i = e;
        }
    }

    private static IEnumerable<string> Srcs(string xml, string element)
    {
        int i = 0;
        while ((i = xml.IndexOf("<" + element, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int e = xml.IndexOf('>', i);
            if (e < 0) yield break;
            var src = HtmlText.Attr(xml.Substring(i, e - i), "src");
            if (!string.IsNullOrEmpty(src)) yield return src;
            i = e;
        }
    }
}

/// <summary>Word .docx: paragraphs, headings (by style name "heading N" / outline level), tables, line breaks.</summary>
public static class DocxImporter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static ImportedDocument Import(Package pkg, string fallbackTitle)
    {
        var doc = new ImportedDocument { Format = "DOCX", Title = fallbackTitle };
        var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (pkg.Find("word/styles.xml") != null)
        {
            foreach (var st in pkg.Xml("word/styles.xml").Descendants(W + "style"))
            {
                var id = (string?)st.Attribute(W + "styleId"); if (id == null) continue;
                var name = ((string?)st.Element(W + "name")?.Attribute(W + "val") ?? "").ToLowerInvariant();
                var outline = st.Descendants(W + "outlineLvl").FirstOrDefault()?.Attribute(W + "val");
                if (name == "title") levels[id] = 1;
                else if (name.StartsWith("heading ") && int.TryParse(name.Substring(8), out var lv)) levels[id] = lv;
                else if (outline != null && int.TryParse(outline.Value, out var ol) && ol < 9) levels[id] = ol + 1;
            }
        }
        if (pkg.Find("docProps/core.xml") != null)
        {
            var t = pkg.Xml("docProps/core.xml").Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim();
            if (!string.IsNullOrEmpty(t)) doc.Title = t;
        }
        var body = pkg.Xml("word/document.xml").Descendants(W + "body").First();
        var tb = new TextBuilder();
        foreach (var p in body.Descendants(W + "p"))
        {
            if (p.Ancestors(W + "p").Any()) continue;   // text boxes inside a paragraph are read with it
            var style = (string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
            var outline = p.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val");
            int level = style != null && levels.TryGetValue(style, out var l) ? l
                : outline != null && int.TryParse(outline.Value, out var o) && o < 9 ? o + 1 : 0;
            tb.Break(Math.Min(level, 6));
            foreach (var node in p.Descendants())
            {
                if (node.Name == W + "t") tb.Text(node.Value);
                else if (node.Name == W + "tab") tb.Text(" ");
                else if (node.Name == W + "br" || node.Name == W + "cr")
                {
                    if ((string?)node.Attribute(W + "type") == "page") continue;
                    tb.Break(level);
                }
                else if (node.Name == W + "noBreakHyphen") tb.Text("-");
            }
        }
        doc.Text = tb.ToString();
        return doc;
    }
}
