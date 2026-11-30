using System.Text;
using System.Xml;
using ThaiBraille.Core.Formatting;

namespace ThaiBraille.Core.Output;

public static class BrailleAscii
{
    /// <summary>
    /// North American Braille ASCII, indexed by the 6-dot pattern value (dot1 = bit0 … dot6 = bit5).
    /// Cross-checked against liblouis en-us-brf.dis in the test suite.
    /// </summary>
    public const string Table = " A1B'K2L@CIF/MSP\"E3H9O6R^DJG>NTQ,*5<-U8V.%[$+X!&;:4\\0Z7(_?W]#Y)=";

    public static char FromCell(char cell) => Table[(cell - 0x2800) & 0x3F]; // dots 7–8 cannot be shown in BRF
    public static char ToCell(char ascii)
    {
        int i = Table.IndexOf(char.ToUpperInvariant(ascii));
        if (i < 0) throw new FormatException($"'{ascii}' is not Braille ASCII");
        return (char)(0x2800 + i);
    }
}

public static class BrailleWriters
{
    /// <summary>Unicode braille text: one line per braille line, form feed between pages.</summary>
    public static string ToUnicodeText(BrailleDocument doc, bool reviewMarks = false)
    {
        var sb = new StringBuilder();
        var all = doc.Render(reviewMarks).ToList();
        int i = 0;
        for (int p = 0; p < doc.Pages.Count; p++)
        {
            if (p > 0) sb.Append('\f');
            foreach (var _ in doc.Pages[p].Lines) sb.Append(all[i++].TrimEnd('⠀')).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>BRF (Braille ASCII) with CRLF line ends and form feeds between pages, as embossers expect.</summary>
    public static string ToBrf(BrailleDocument doc) => ToBrf(doc, 0, doc.Pages.Count);

    /// <summary>BRF of <paramref name="count"/> pages from <paramref name="first"/> (one volume of a book).</summary>
    public static string ToBrf(BrailleDocument doc, int first, int count)
    {
        var sb = new StringBuilder();
        for (int p = first; p < Math.Min(doc.Pages.Count, first + count); p++)
        {
            if (p > first) sb.Append('\f');
            foreach (var line in doc.Pages[p].Lines)
            {
                foreach (var c in line.ToString().TrimEnd('⠀')) sb.Append(BrailleAscii.FromCell(c));
                sb.Append("\r\n");
            }
        }
        return sb.ToString();
    }

    /// <summary>PEF 1.0 (Portable Embosser Format): one PEF volume per volume of the book.</summary>
    /// <param name="source">The print text of the lines (<see cref="SourceMap.Build"/>), kept in the metadata so
    /// Thai Braille Studio can read the file back exactly; other programs ignore it.</param>
    public static string ToPef(BrailleDocument doc, string title, string language = "th", bool duplex = false, string? source = null)
    {
        const string ns = "http://www.daisy.org/ns/2008/pef";
        const string dc = "http://purl.org/dc/elements/1.1/";
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, settings))
        {
            w.WriteStartDocument();
            w.WriteStartElement("pef", ns);
            w.WriteAttributeString("version", "2008-1");
            w.WriteStartElement("head", ns);
            w.WriteStartElement("meta", ns);
            w.WriteAttributeString("xmlns", "dc", null, dc);
            w.WriteElementString("format", dc, "application/x-pef+xml");
            w.WriteElementString("identifier", dc, "urn:uuid:" + Guid.NewGuid());
            w.WriteElementString("title", dc, title);
            w.WriteElementString("language", dc, language);
            w.WriteElementString("date", dc, DateTime.UtcNow.ToString("yyyy-MM-dd"));
            w.WriteElementString("creator", dc, "ThaiBraille Studio (BrailleCore)");
            if (source is not null) w.WriteElementString("tbs", "source", SourceMap.PefNamespace, source);
            w.WriteEndElement(); w.WriteEndElement();
            w.WriteStartElement("body", ns);
            var volumes = doc.Volumes.Count > 0 ? doc.Volumes : new List<VolumeInfo> { new(1, 0, doc.Pages.Count, 1, 1, null, null) };
            foreach (var v in volumes)
            {
                w.WriteStartElement("volume", ns);
                w.WriteAttributeString("cols", doc.CellsPerLine.ToString());
                w.WriteAttributeString("rows", doc.LinesPerPage.ToString());
                w.WriteAttributeString("rowgap", "0");
                w.WriteAttributeString("duplex", duplex ? "true" : "false");
                w.WriteStartElement("section", ns);
                foreach (var page in doc.Pages.Skip(v.FirstPage).Take(v.PageCount))
                {
                    w.WriteStartElement("page", ns);
                    foreach (var line in page.Lines) w.WriteElementString("row", ns, line.ToString().TrimEnd('⠀'));
                    w.WriteEndElement();
                }
                w.WriteEndElement(); w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
