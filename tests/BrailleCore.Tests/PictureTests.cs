using ThaiBraille.Core.Formatting;
using ThaiBraille.Core;
using ThaiBraille.Core.Graphics;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.WordAddin.Logic;

/// <summary>Pictures in Word documents: read from Word's XML, kept settings, translated as tactile graphics.</summary>
static class PictureTests
{
    static string Square(string dir)
    {
        var img = new GrayImage(120, 120);
        for (int y = 0; y < 120; y++) for (int x = 0; x < 120; x++) img[x, y] = 255;
        for (int i = 10; i < 110; i++) { img[i, 10] = img[i, 109] = img[10, i] = img[109, i] = 0; img[i, 11] = img[i, 108] = img[11, i] = img[108, i] = 0; }
        var path = Path.Combine(dir, "square.png");
        img.SavePng(path);
        return path;
    }

    public static void Run(T t, ThaiSegmenter seg)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tbs-pic-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var png = Square(dir);
        var bytes = File.ReadAllBytes(png);

        t.Test("Word XML: pictures in document order with alt text and bytes; charts and links left out", () =>
        {
            var b64 = Convert.ToBase64String(bytes);
            var xml = $@"<?xml version=""1.0"" standalone=""yes""?>
<pkg:package xmlns:pkg=""http://schemas.microsoft.com/office/2006/xmlPackage"">
 <pkg:part pkg:name=""/_rels/.rels""><pkg:xmlData><Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships""/></pkg:xmlData></pkg:part>
 <pkg:part pkg:name=""/word/document.xml""><pkg:xmlData>
  <w:document xmlns:w=""http://schemas.openxmlformats.org/wordprocessingml/2006/main"" xmlns:wp=""http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing""
     xmlns:a=""http://schemas.openxmlformats.org/drawingml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships""
     xmlns:v=""urn:schemas-microsoft-com:vml"" xmlns:o=""urn:schemas-microsoft-com:office:office""><w:body>
   <w:p><w:r><w:drawing><wp:inline><wp:docPr id=""1"" name=""Picture 1"" descr=""แผนที่ประเทศไทย""/><a:graphic><a:graphicData><a:blip r:embed=""rId5""/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>
   <w:p><w:r><w:drawing><wp:inline><wp:docPr id=""2"" name=""Chart 2""/><a:graphic><a:graphicData><c:chart xmlns:c=""x"" r:id=""rId9""/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>
   <w:p><w:r><w:drawing><wp:anchor><wp:docPr id=""3"" name=""Picture 3"" title=""วงกลม""/><a:graphic><a:graphicData><a:blip r:embed=""rId5""/></a:graphicData></a:graphic></wp:anchor></w:drawing></w:r></w:p>
   <w:p><w:r><w:pict><v:shape id=""_x0000_i1025"" alt=""ภาพเก่า""><v:imagedata r:id=""rId5"" o:title=""""/></v:shape></w:pict></w:r></w:p>
   <w:p><w:r><w:drawing><wp:inline><wp:docPr id=""4"" name=""Linked""/><a:graphic><a:graphicData><a:blip r:link=""rId7""/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>
  </w:body></w:document></pkg:xmlData></pkg:part>
 <pkg:part pkg:name=""/word/_rels/document.xml.rels""><pkg:xmlData><Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
   <Relationship Id=""rId5"" Type=""image"" Target=""media/image1.png""/><Relationship Id=""rId7"" Type=""image"" Target=""http://x/y.png"" TargetMode=""External""/></Relationships></pkg:xmlData></pkg:part>
 <pkg:part pkg:name=""/word/media/image1.png"" pkg:contentType=""image/png"" pkg:compression=""store""><pkg:binaryData>{b64}</pkg:binaryData></pkg:part>
</pkg:package>";
            var pics = WordPictures.Parse(xml);
            T.Eq(3, pics.Count);
            T.Eq("แผนที่ประเทศไทย", pics[0].AltText); T.True(pics[0].Inline, "inline");
            T.Eq("วงกลม", pics[1].AltText); T.True(!pics[1].Inline && pics[1].Name == "Picture 3", "anchored");
            T.Eq("ภาพเก่า", pics[2].AltText);
            T.True(pics.All(p => p.Bytes.Length == bytes.Length && p.Extension == ".png" && WordPictures.ReadableAsIs(p)), "bytes");
            T.Eq(pics[0].Hash, pics[1].Hash);
            T.Eq(0, WordPictures.Parse("").Count);
        });

        t.Test("picture settings: kept in the document, the default for the rest, what the translator gets", () =>
        {
            var map = new Dictionary<string, PictureSetting>
            {
                ["abc"] = new() { Mode = PictureSetting.Tactile, Options = "แบบ=เส้น กว้าง=20 กลาง", Caption = "แผนที่" },
                ["def"] = new() { Mode = PictureSetting.Skip },
            };
            var back = WordPictures.ParseSettings(WordPictures.SerializeSettings(map));
            T.Eq("แบบ=เส้น กว้าง=20 กลาง", back["abc"].Options); T.Eq("แผนที่", back["abc"].Caption); T.Eq(PictureSetting.Skip, back["def"].Mode);
            T.Eq(null, back["def"].Caption);
            T.Eq(PictureSetting.Describe, WordPictures.SettingFor(back, "zzz", "Describe").Mode);
            T.Eq(PictureSetting.Tactile, WordPictures.SettingFor(back, "zzz", "Tactile").Mode);
            T.Eq(null, WordPictures.Region(5, "a.png", back["def"], "x"));
            var r = WordPictures.Region(5, "a.png", back["abc"], "alt");
            T.Eq("a.png", (string)r["path"]); T.Eq("แผนที่", (string)r["caption"]);
            var d = WordPictures.Region(5, null, new PictureSetting { Mode = PictureSetting.Tactile, Options = "หน้าใหม่" }, "วงกลม");
            T.True(!d.ContainsKey("path") && (string)d["caption"] == "ภาพ: วงกลม" && (string)d["options"] == "หน้าใหม่", "no file: described");
            T.Eq("ภาพ", (string)WordPictures.Region(0, null, new PictureSetting { Mode = PictureSetting.Describe }, "")["caption"]);
            T.Eq(0, WordPictures.ParseSettings("not json").Count);
        });

        t.Test("pictures translated where they are: graphic, caption, size, centred, new page, described", () =>
        {
            var p = new BrailleProfile { Table = "th-g1.utb", CellsPerLine = 30, LinesPerPage = 25, PageNumbers = PageNumberPosition.TopLeft, MarginsAtPrint = true };
            var e = new BrailleEngine(p, seg);
            var text = "ก่อนภาพ\nหลังภาพ";
            int at = text.IndexOf('\n') + 1;
            var plain = e.Translate(text).Document;
            var withPic = e.Translate(text, graphics: new[] { new GraphicRegion(at, png, "กว้าง=10 กลาง", "สี่เหลี่ยม") }).Document;
            var lines = withPic.Pages.SelectMany(pg => pg.Lines).ToList();
            var graphic = lines.Where(l => l.IsGraphic).ToList();
            T.True(graphic.Count >= 4, "graphic lines " + graphic.Count);
            T.True(graphic.Skip(1).Where(l => l.ToString().Trim('⠀').Length > 0).All(l => l.ToString().StartsWith("⠀⠀⠀") && l.ToString().Length <= 20), "centred, 10 cells wide");
            int before = lines.FindIndex(l => l.IsGraphic);
            T.True(before > 0 && lines.Skip(before + graphic.Count).Any(l => l.Spans.Count > 0), "text goes on after the picture");
            T.Eq(1, plain.Pages.Count);
            var newPage = e.Translate(text, graphics: new[] { new GraphicRegion(at, png, "หน้าใหม่", "") }).Document;
            T.Eq(2, newPage.Pages.Count);
            T.True(newPage.Pages[1].Lines.Any(l => l.IsGraphic), "the picture starts page 2");
            var described = e.Translate(text, graphics: new[] { new GraphicRegion(at, null, "", "ภาพ: วงกลม") }).Document;
            var cap = described.Pages.SelectMany(pg => pg.Lines).Where(l => l.IsGraphic).ToList();
            T.True(cap.Count >= 1 && cap.All(l => l.ToString().Length <= 30), "caption only");
            var missing = e.Translate(text, graphics: new[] { new GraphicRegion(at, Path.Combine(dir, "gone.png"), "", "วงกลม") }).Document;
            T.True(missing.Pages.SelectMany(pg => pg.Lines).Any(l => l.IsGraphic), "a missing file keeps its caption");
            T.True(e.Translate(text, graphics: new[] { new GraphicRegion(at, null, "", "") }).Document.Pages.SelectMany(pg => pg.Lines).All(l => !l.IsGraphic), "nothing to show: nothing");
        });

        t.Test("marker options: size, centre, new page, specks round trip", () =>
        {
            var (o, rest) = TactileGraphic.ParseOptions("แบบ=เส้น กว้าง=20 สูง=12 กลาง หน้าใหม่ ลบจุด=5 แผนที่");
            T.True(o.Cells == 20 && o.Lines == 12 && o.Center && o.NewPage && o.MinSpeck == 5 && o.Mode == TactileMode.Lines, "parsed");
            T.Eq("แผนที่", rest);
            T.Eq("แบบ=เส้น ลบจุด=5 กว้าง=20 สูง=12 กลาง หน้าใหม่", TactileGraphic.FormatOptions(o));
            // the add-in's reading of the same words gives the same words back
            var m = TactileLogic.MarkerOptions.Parse("แบบ=เส้น เข้ม=90 กว้าง=20 สูง=12 กลาง หน้าใหม่ ลบจุด=5 กลับสี หนา=1");
            T.Eq(TactileGraphic.FormatOptions(TactileGraphic.ParseOptions(m.Format()).Options), m.Format());
            T.True(m.Cells == 20 && m.Center && m.NewPage && m.Threshold == 90 && m.Invert && m.Thicken == 1, "fields");
            T.Eq("", new TactileLogic.MarkerOptions().Format());
        });
    }
}
