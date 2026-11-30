using System.Text.Json;
using System.Text.Json.Nodes;
using ThaiBraille.Core.Formatting;

namespace ThaiBraille.Core.Output;

/// <summary>
/// The print text of every braille line, kept with a braille file Thai Braille Studio wrote: inside a PEF
/// (meta element <c>tbs:source</c>) and beside a BRF (<c>file.brf.tbs</c>). Reading the file back uses it for every
/// line whose braille is unchanged, so English words, names and abbreviations come back exactly; lines edited in
/// braille afterwards are read by the back-translator as usual.
/// </summary>
public static class SourceMap
{
    public const string Extension = ".tbs";
    public const string PefNamespace = "urn:thaibraillestudio:source";

    /// <summary>JSON: {"tbs":1,"table":…,"lines":[[cells, text], …]} — cells without leading/trailing blank cells.</summary>
    public static string Build(TranslationResult r, string table)
    {
        var lines = new JsonArray();
        var norm = r.Normalized.Text;
        foreach (var line in r.Document.AllLines)
        {
            if (line.Spans.Count == 0 || line.IsGraphic || line.IsPageNumber || line.IsPrintPage) continue;
            int a = line.Spans.Min(s => s.SourceStart), b = line.Spans.Max(s => s.SourceStart + s.SourceLength);
            if (a < 0 || b > norm.Length || b <= a) continue;
            var cells = line.ToString().Trim('⠀');
            var text = norm[a..b].Replace("\n", " ").Trim();
            if (cells.Length > 0 && text.Length > 0) lines.Add(new JsonArray(cells, text));
        }
        return new JsonObject { ["tbs"] = 1, ["table"] = table, ["lines"] = lines }.ToJsonString(new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>Braille line (without blank cells at its ends) → its print text, in file order (a line can repeat).</summary>
    public sealed class Lookup
    {
        private readonly Dictionary<string, Queue<string>> _lines = new();
        public int Count { get; private set; }
        public int Used { get; private set; }

        public void Add(string cells, string text)
        {
            if (!_lines.TryGetValue(cells, out var q)) _lines[cells] = q = new Queue<string>();
            q.Enqueue(text); Count++;
        }

        /// <summary>The print text of a braille line, if the line is the one written (same cells).</summary>
        public bool TryTake(string cells, out string text)
        {
            text = "";
            if (!_lines.TryGetValue(cells.Trim('⠀'), out var q) || q.Count == 0) return false;
            text = q.Count > 1 ? q.Dequeue() : q.Peek();
            Used++;
            return true;
        }
    }

    public static Lookup? Parse(string json)
    {
        try
        {
            var o = JsonNode.Parse(json) as JsonObject;
            if (o?["tbs"] is null || o["lines"] is not JsonArray arr) return null;
            var l = new Lookup();
            foreach (var e in arr.OfType<JsonArray>())
                if (e.Count >= 2 && e[0]?.GetValue<string>() is string c && e[1]?.GetValue<string>() is string t) l.Add(c, t);
            return l.Count > 0 ? l : null;
        }
        catch { return null; }
    }

    /// <summary>The source kept with <paramref name="path"/>: inside a PEF, or file.brf.tbs beside it.</summary>
    public static Lookup? For(string path)
    {
        try
        {
            if (File.Exists(path + Extension)) return Parse(File.ReadAllText(path + Extension));
            if (path.EndsWith(".pef", StringComparison.OrdinalIgnoreCase))
            {
                var doc = System.Xml.Linq.XDocument.Load(path);
                var el = doc.Descendants().FirstOrDefault(e => e.Name.NamespaceName == PefNamespace && e.Name.LocalName == "source");
                return el is null ? null : Parse(el.Value);
            }
        }
        catch { }
        return null;
    }
}
