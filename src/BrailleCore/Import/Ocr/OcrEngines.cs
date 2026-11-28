using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThaiBraille.Core.Import.Ocr;

public interface IOcrEngine
{
    string Name { get; }
    /// <summary>Text of one page image as paragraphs (one line each, Markdown headings allowed).</summary>
    string Recognize(byte[] image, string mime, CancellationToken cancel);
}

/// <summary>
/// Typhoon OCR (SCB 10X): a Thai/English vision-language OCR model, through any OpenAI-compatible endpoint —
/// the opentyphoon.ai API (needs an API key; page images are sent to that service) or a model served on the
/// school's own machine with vLLM or Ollama (nothing leaves the computer).
/// </summary>
public sealed class TyphoonOcr : IOcrEngine
{
    public const string DefaultUrl = "https://api.opentyphoon.ai/v1";
    public const string DefaultModel = "typhoon-ocr";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly string _url, _model, _key, _figureLanguage;

    public TyphoonOcr(string? url = null, string? model = null, string? apiKey = null, string figureLanguage = "Thai")
    {
        _url = (string.IsNullOrWhiteSpace(url) ? DefaultUrl : url!).TrimEnd('/');
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model!;
        _key = apiKey ?? Environment.GetEnvironmentVariable("TYPHOON_OCR_API_KEY") ?? Environment.GetEnvironmentVariable("TYPHOON_API_KEY") ?? "";
        _figureLanguage = figureLanguage == "English" ? "English" : "Thai";
        if (_url.StartsWith(DefaultUrl, StringComparison.OrdinalIgnoreCase) && _key.Length == 0)
            throw new InvalidOperationException("Typhoon OCR ต้องใช้ API key จาก opentyphoon.ai (ตั้งในหน้าตั้งค่า หรือ TYPHOON_API_KEY)");
    }

    public string Name => "Typhoon OCR (" + _model + ")";

    public static string Prompt(string figureLanguage)
    {
        // The exact Typhoon OCR v1.5 prompt (Apache-2.0, SCB 10X; see data/ocr/NOTICE.md), embedded in the assembly.
        using var s = typeof(TyphoonOcr).Assembly.GetManifestResourceStream("ThaiBraille.Core.typhoon-ocr-v1.5-prompt.txt")
            ?? throw new FileNotFoundException("typhoon-ocr-v1.5-prompt.txt");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().Replace("{figure_language}", figureLanguage);
    }

    public string Recognize(byte[] image, string mime, CancellationToken cancel)
    {
        var body = new JsonObject
        {
            ["model"] = _model,
            ["max_tokens"] = 16384,
            ["temperature"] = 0.1,
            ["top_p"] = 0.6,
            ["repetition_penalty"] = 1.1,
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = Prompt(_figureLanguage) },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:" + mime + ";base64," + Convert.ToBase64String(image) } }),
            }),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, _url + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (_key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        using var resp = Http.Send(req, cancel);
        var json = resp.Content.ReadAsStringAsync(cancel).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Typhoon OCR ตอบกลับ {(int)resp.StatusCode}: {Short(json)}");
        var content = JsonNode.Parse(json)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
        return OcrText.FromMarkdown(content);
    }

    private static string Short(string s) => s.Length > 300 ? s.Substring(0, 300) + "…" : s;
}

/// <summary>Tesseract OCR (Apache-2.0) with the Thai and English models, run as a program. Works offline.</summary>
public sealed class TesseractOcr : IOcrEngine
{
    private readonly string _exe, _langs;

    public TesseractOcr(string? exe = null, string langs = "tha+eng")
    {
        _exe = exe ?? Find() ?? throw new FileNotFoundException("ไม่พบ Tesseract OCR — ติดตั้ง Tesseract พร้อมภาษาไทย (tha) หรือระบุตำแหน่ง tesseract.exe");
        _langs = langs;
    }

    public string Name => "Tesseract (" + _langs + ")";

    public static string? Find()
    {
        var env = Environment.GetEnvironmentVariable("TBS_TESSERACT");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        var names = OperatingSystem.IsWindows() ? new[] { "tesseract.exe" } : new[] { "tesseract" };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var n in names)
            {
                try { var p = Path.Combine(dir.Trim('"'), n); if (File.Exists(p)) return p; } catch { }
            }
        if (OperatingSystem.IsWindows())
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
            {
                var p = Path.Combine(root, "Tesseract-OCR", "tesseract.exe");
                if (File.Exists(p)) return p;
            }
        return null;
    }

    public string Recognize(byte[] image, string mime, CancellationToken cancel)
    {
        var ext = mime switch { "image/jpeg" => ".jpg", "image/tiff" => ".tif", "image/jp2" => ".jp2", "image/bmp" => ".bmp", "image/gif" => ".gif", "image/webp" => ".webp", _ => ".png" };
        var tmp = Path.Combine(Path.GetTempPath(), "tbs-ocr-" + Guid.NewGuid().ToString("N") + ext);
        File.WriteAllBytes(tmp, image);
        try
        {
            var psi = new ProcessStartInfo(_exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { tmp, "stdout", "-l", _langs, "--psm", "3", "-c", "preserve_interword_spaces=1" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(300_000)) { try { p.Kill(true); } catch { } throw new TimeoutException("Tesseract ใช้เวลานานเกินไป"); }
            if (p.ExitCode != 0) throw new InvalidOperationException("Tesseract: " + err.Result.Trim());
            return OcrText.FromPlainLines(OcrText.CleanTesseract(outp));
        }
        finally { try { File.Delete(tmp); } catch { } }
    }
}

public static class OcrText
{
    private static bool IsThaiConsonant(char c) => c >= '\u0E01' && c <= '\u0E2E';

    /// <summary>
    /// Tesseract on Thai: drops lines made only of stray marks (tone marks and upper vowels read as their own line)
    /// and removes spaces it puts before vowels and tone marks; wider gaps become one space.
    /// </summary>
    public static string CleanTesseract(string text)
    {
        var sb = new StringBuilder();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            if (raw.Trim().Length > 0 && !HasRealWord(raw)) continue;
            // a space before a vowel or mark that cannot begin a syllable is an OCR artefact
            var line = System.Text.RegularExpressions.Regex.Replace(raw, @"(?<=[\u0E01-\u0E2E]) (?=[\u0E30-\u0E3A\u0E45\u0E47-\u0E4E])", "");
            line = System.Text.RegularExpressions.Regex.Replace(line, @" {2,}", " ");
            sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    private static bool HasRealWord(string line)
    {
        foreach (var tok in line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (tok.Length < 3 && !(tok.Length == 2 && tok.All(char.IsDigit))) continue;
            int thai = tok.Count(IsThaiConsonant), latin = tok.Count(c => c < 128 && char.IsLetter(c)), digits = tok.Count(char.IsDigit);
            if (thai >= 2 || latin >= 3 || digits >= 2 || (thai >= 1 && tok.Length >= 4)) return true;
        }
        return false;
    }

    private static bool IsThai(char c) => c >= '฀' && c <= '๿';

    /// <summary>Lines separated by blank lines become paragraphs; lines inside a paragraph are joined (Thai without a space).</summary>
    public static string FromPlainLines(string text)
    {
        var tb = new StringBuilder(); var para = new StringBuilder();
        void Flush() { var p = para.ToString().Trim(); if (p.Length > 0) tb.Append(p).Append('\n'); para.Clear(); }
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line == "\f") { Flush(); continue; }
            if (para.Length > 0)
            {
                char a = para[para.Length - 1], b = line[0];
                if (!(IsThai(a) && IsThai(b))) para.Append(' ');
            }
            para.Append(line);
        }
        Flush();
        return tb.ToString().TrimEnd('\n');
    }

    /// <summary>Typhoon OCR Markdown → paragraph text: headings kept, tables and figures flattened, page numbers dropped.</summary>
    public static string FromMarkdown(string md)
    {
        md = md.Replace("\r", "");
        md = System.Text.RegularExpressions.Regex.Replace(md, @"<page_number>.*?</page_number>", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        md = System.Text.RegularExpressions.Regex.Replace(md, @"<figure>(.*?)</figure>", m => "\n\n[ภาพ: " + m.Groups[1].Value.Trim().Replace('\n', ' ') + "]\n\n", System.Text.RegularExpressions.RegexOptions.Singleline);
        md = System.Text.RegularExpressions.Regex.Replace(md, @"<table.*?</table>", m => "\n\n" + HtmlText.Convert(m.Value).Text + "\n\n", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        md = System.Text.RegularExpressions.Regex.Replace(md, @"^```.*$", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        var tb = new StringBuilder(); var para = new StringBuilder();
        void Flush() { var p = para.ToString().Trim(); if (p.Length > 0) tb.Append(p).Append('\n'); para.Clear(); }
        foreach (var raw in md.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { Flush(); continue; }
            var hm = System.Text.RegularExpressions.Regex.Match(line, @"^(#{1,6})\s+(.*)$");
            if (hm.Success) { Flush(); tb.Append(hm.Groups[1].Value).Append(' ').Append(Inline(hm.Groups[2].Value)).Append('\n'); continue; }
            var lm = System.Text.RegularExpressions.Regex.Match(line, @"^([-*+]|\d+[.)])\s+(.*)$");
            if (lm.Success) { Flush(); para.Append(lm.Groups[1].Value.Length > 1 || char.IsDigit(lm.Groups[1].Value[0]) ? lm.Groups[1].Value + " " : "").Append(Inline(lm.Groups[2].Value)); Flush(); continue; }
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"^\|?\s*:?-{3,}")) continue;   // Markdown table rule
            if (line.StartsWith('|')) { Flush(); para.Append(Inline(line.Trim('|').Replace("|", " "))); Flush(); continue; }
            if (para.Length > 0 && !(IsThai(para[para.Length - 1]) && IsThai(line[0]))) para.Append(' ');
            para.Append(Inline(line));
        }
        Flush();
        return tb.ToString().TrimEnd('\n');
    }

    private static string Inline(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(\*\*|__)(.+?)\1", "$2");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?!\w)", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"!\[(.*?)\]\(.*?\)", m => m.Groups[1].Value.Length > 0 ? "[ภาพ: " + m.Groups[1].Value + "]" : "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[(.*?)\]\((.*?)\)", "$1");
        s = s.Replace("<br>", " ").Replace("<br/>", " ").Replace("<br />", " ");
        return System.Net.WebUtility.HtmlDecode(s).Trim();
    }
}

public static class OcrFactory
{
    /// <summary>
    /// kind: none | auto | typhoon | tesseract. "auto" uses Typhoon when a key or a local server URL is given,
    /// otherwise Tesseract if installed, otherwise none.
    /// </summary>
    public static IOcrEngine? Create(string? kind, string? url = null, string? model = null, string? apiKey = null,
        string? tesseractPath = null, string? langs = null)
    {
        kind = (kind ?? "auto").Trim().ToLowerInvariant();
        bool hasKey = !string.IsNullOrEmpty(apiKey) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TYPHOON_OCR_API_KEY"))
                      || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TYPHOON_API_KEY"));
        bool localUrl = !string.IsNullOrWhiteSpace(url) && !url!.StartsWith(TyphoonOcr.DefaultUrl, StringComparison.OrdinalIgnoreCase);
        switch (kind)
        {
            case "none": case "off": case "": return null;
            case "typhoon": return new TyphoonOcr(url, model, apiKey);
            case "tesseract": return new TesseractOcr(string.IsNullOrWhiteSpace(tesseractPath) ? null : tesseractPath, string.IsNullOrWhiteSpace(langs) ? "tha+eng" : langs!);
            case "auto":
                if (hasKey || localUrl) return new TyphoonOcr(url, model, apiKey);
                var t = string.IsNullOrWhiteSpace(tesseractPath) ? TesseractOcr.Find() : tesseractPath;
                return t != null && File.Exists(t) ? new TesseractOcr(t, string.IsNullOrWhiteSpace(langs) ? "tha+eng" : langs!) : null;
            default: throw new ArgumentException("OCR: none, auto, typhoon หรือ tesseract");
        }
    }
}
