#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using ThaiBraille.Client;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>A picture in Word's XML (Range.WordOpenXML, flat OPC): its alt text and the picture file's bytes.</summary>
    public sealed class OpcPicture
    {
        public string Id = "", Name = "", Description = "", Title = "", ContentType = "", PartName = "";
        public byte[] Bytes;
        public bool Inline;

        /// <summary>The alt text a reader would want: the description, else the title.</summary>
        public string AltText { get { return (Description.Length > 0 ? Description : Title).Trim(); } }

        public string Hash { get { return WordPictures.Hash(Bytes); } }

        /// <summary>The file extension of the picture part (.png, .jpeg, .emf …).</summary>
        public string Extension
        {
            get
            {
                int dot = PartName.LastIndexOf('.');
                return dot >= 0 ? PartName.Substring(dot).ToLowerInvariant() : ".bin";
            }
        }
    }

    /// <summary>How one picture of a document is translated, kept in the document (a document variable).</summary>
    public sealed class PictureSetting
    {
        public const string Tactile = "tactile", Describe = "describe", Skip = "skip";
        public string Mode = Tactile;
        /// <summary>The [[ภาพนูน …]] option words: แบบ=เส้น เข้ม=128 กว้าง=20 กลาง หน้าใหม่ …</summary>
        public string Options = "";
        /// <summary>The caption above the picture; null = the picture's alt text in Word.</summary>
        public string Caption;
    }

    /// <summary>Pictures in Word documents: reading them from Word's XML, their settings, and what the translator gets.</summary>
    public static class WordPictures
    {
        public const string Variable = "ThaiBrailleStudio.Pictures";
        public static readonly string[] DefaultModes = { "Tactile", "Describe", "Skip" };
        public static readonly string[] DefaultModeNames =
        {
            "แปลเป็นภาพนูน พร้อมคำอธิบายภาพ (ค่าเริ่มต้น)",
            "แปลเฉพาะคำอธิบายภาพ (Alt Text)",
            "ไม่แปลรูปภาพ (แบบเดิม)",
        };
        public static readonly string[] ModeNames = { "ภาพนูน พร้อมคำอธิบายภาพ", "เฉพาะคำอธิบายภาพ", "ไม่แปลภาพนี้" };
        public static readonly string[] Modes = { PictureSetting.Tactile, PictureSetting.Describe, PictureSetting.Skip };

        private static readonly XNamespace Pkg = "http://schemas.microsoft.com/office/2006/xmlPackage";
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
        private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";
        private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

        /// <summary>The pictures of a flat-OPC package (Word's Range.WordOpenXML), in document order. Drawings that are
        /// not pictures (charts, text boxes, shapes) and linked pictures with no copy in the file are left out.</summary>
        public static List<OpcPicture> Parse(string flatOpc)
        {
            var list = new List<OpcPicture>();
            if (string.IsNullOrWhiteSpace(flatOpc)) return list;
            var pkg = XDocument.Parse(flatOpc);
            var parts = pkg.Root.Elements(Pkg + "part").ToDictionary(p => (string)p.Attribute(Pkg + "name") ?? "", p => p);
            XElement docPart;
            if (!parts.TryGetValue("/word/document.xml", out docPart)) return list;
            // relationships of the document part: id → target part name
            var rels = new Dictionary<string, string>();
            XElement relPart;
            if (parts.TryGetValue("/word/_rels/document.xml.rels", out relPart))
                foreach (var r in relPart.Descendants(Rel + "Relationship"))
                {
                    var target = (string)r.Attribute("Target") ?? "";
                    if ((string)r.Attribute("TargetMode") == "External") continue;
                    rels[(string)r.Attribute("Id") ?? ""] = target.StartsWith("/") ? target : "/word/" + target;
                }
            var body = docPart.Descendants(W + "body").FirstOrDefault() ?? docPart;
            foreach (var e in body.Descendants())
            {
                OpcPicture pic = null;
                string rid = null;
                if (e.Name == Wp + "inline" || e.Name == Wp + "anchor")
                {
                    var blip = e.Descendants(A + "blip").FirstOrDefault();
                    if (blip == null) continue;                                  // a chart, a text box, a shape
                    rid = (string)blip.Attribute(R + "embed");
                    var pr = e.Element(Wp + "docPr");
                    pic = new OpcPicture
                    {
                        Inline = e.Name == Wp + "inline",
                        Id = (string)pr?.Attribute("id") ?? "", Name = (string)pr?.Attribute("name") ?? "",
                        Description = (string)pr?.Attribute("descr") ?? "", Title = (string)pr?.Attribute("title") ?? "",
                    };
                }
                else if (e.Name == W + "pict")                                   // older documents (VML)
                {
                    var data = e.Descendants(V + "imagedata").FirstOrDefault();
                    if (data == null) continue;
                    rid = (string)data.Attribute(R + "id");
                    var shape = data.Parent;
                    pic = new OpcPicture
                    {
                        Inline = true, Id = (string)shape?.Attribute("id") ?? "",
                        Description = (string)shape?.Attribute("alt") ?? "", Title = (string)data.Attribute(O + "title") ?? "",
                    };
                }
                if (pic == null || string.IsNullOrEmpty(rid)) continue;
                string partName;
                XElement part;
                if (!rels.TryGetValue(rid, out partName) || !parts.TryGetValue(partName, out part)) continue;
                var bin = part.Element(Pkg + "binaryData");
                if (bin == null) continue;
                try { pic.Bytes = Convert.FromBase64String(bin.Value); } catch (FormatException) { continue; }
                pic.PartName = partName;
                pic.ContentType = (string)part.Attribute(Pkg + "contentType") ?? "";
                list.Add(pic);
            }
            return list;
        }

        /// <summary>A short name for a picture's content: the same picture twice shares its settings.</summary>
        public static string Hash(byte[] bytes)
        {
            using (var sha = SHA1.Create())
                return string.Concat(sha.ComputeHash(bytes ?? new byte[0]).Take(10).Select(b => b.ToString("x2")));
        }

        /// <summary>True when the translator reads the picture as it is (PNG, BMP); others are converted to PNG first.</summary>
        public static bool ReadableAsIs(OpcPicture p)
        {
            return p.Extension == ".png" || p.Extension == ".bmp" || p.ContentType == "image/png" || p.ContentType == "image/bmp";
        }

        // ------------------------------------------------------------------ settings in the document

        public static Dictionary<string, PictureSetting> ParseSettings(string json)
        {
            var map = new Dictionary<string, PictureSetting>();
            if (string.IsNullOrWhiteSpace(json)) return map;
            Dictionary<string, object> d;
            try { d = MiniJson.Parse(json) as Dictionary<string, object>; } catch { return map; }
            if (d == null) return map;
            foreach (var kv in d)
            {
                var o = kv.Value as Dictionary<string, object>;
                if (o == null) continue;
                Func<string, string> s = k => { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; };
                var mode = s("mode");
                map[kv.Key] = new PictureSetting
                {
                    Mode = Modes.Contains(mode) ? mode : PictureSetting.Tactile,
                    Options = s("options") ?? "",
                    Caption = s("caption"),
                };
            }
            return map;
        }

        public static string SerializeSettings(Dictionary<string, PictureSetting> map)
        {
            var d = new Dictionary<string, object>();
            foreach (var kv in map.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var o = new Dictionary<string, object> { { "mode", kv.Value.Mode }, { "options", kv.Value.Options ?? "" } };
                if (kv.Value.Caption != null) o["caption"] = kv.Value.Caption;
                d[kv.Key] = o;
            }
            return MiniJson.Write(d);
        }

        /// <summary>The setting of a picture: its own, else the default for the document.</summary>
        public static PictureSetting SettingFor(Dictionary<string, PictureSetting> map, string hash, string defaultMode)
        {
            PictureSetting s;
            if (map != null && hash != null && map.TryGetValue(hash, out s)) return s;
            return new PictureSetting
            {
                Mode = defaultMode == "Describe" ? PictureSetting.Describe : defaultMode == "Skip" ? PictureSetting.Skip : PictureSetting.Tactile,
            };
        }

        /// <summary>What the translator gets for one picture ({at, path?, options, caption}), or null (not translated).
        /// <paramref name="path"/> = the picture as a file the translator reads (null when it could not be made).</summary>
        public static Dictionary<string, object> Region(int at, string path, PictureSetting s, string altText)
        {
            if (s == null || s.Mode == PictureSetting.Skip) return null;
            var caption = (s.Caption ?? altText ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            var d = new Dictionary<string, object> { { "at", at } };
            if (s.Mode == PictureSetting.Tactile && path != null)
            {
                d["path"] = path;
                d["options"] = s.Options ?? "";
                d["caption"] = caption;
            }
            else
            {
                // in words only: "ภาพ: …", so the reader knows a picture is here
                d["caption"] = caption.Length > 0 ? "ภาพ: " + caption : "ภาพ";
                // a new page asked for stays
                if ((s.Options ?? "").Split(' ').Contains("หน้าใหม่")) d["options"] = "หน้าใหม่";
            }
            return d;
        }

        /// <summary>One line about a picture for the list: "2. ภาพนูน (กว้าง 20) — แผนที่ประเทศไทย".</summary>
        public static string Describe(int number, PictureSetting s, string altText, bool own)
        {
            int i = Array.IndexOf(Modes, s.Mode);
            var what = i >= 0 ? ModeNames[i] : s.Mode;
            var caption = (s.Caption ?? altText ?? "").Trim();
            return string.Format("{0}. {1}{2} — {3}", number, what, own ? " (จัดรูปแบบแล้ว)" : "",
                caption.Length > 0 ? caption : "ไม่มีคำอธิบายภาพ");
        }
    }
}
