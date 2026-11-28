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
        _model = !string.IsNullOrWhiteSpace(model) ? model! : OcrUpdater.ChosenModel(url) ?? DefaultModel;
        _key = ResolveKey(apiKey);
        _figureLanguage = figureLanguage == "English" ? "English" : "Thai";
        if (_url.StartsWith(DefaultUrl, StringComparison.OrdinalIgnoreCase) && _key.Length == 0)
            throw new InvalidOperationException("Typhoon OCR ต้องใช้ API key จาก opentyphoon.ai (ตั้งในหน้าตั้งค่า หรือ TYPHOON_API_KEY)");
    }

    public string Name => "Typhoon OCR (" + _model + ")";

    /// <summary>Key given here, else TYPHOON_OCR_API_KEY / TYPHOON_API_KEY, else the one saved in the settings.</summary>
    public static string ResolveKey(string? apiKey)
    {
        if (!string.IsNullOrWhiteSpace(apiKey)) return apiKey!.Trim();
        var env = Environment.GetEnvironmentVariable("TYPHOON_OCR_API_KEY") ?? Environment.GetEnvironmentVariable("TYPHOON_API_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        return SecretStore.LoadTyphoonKey() ?? "";
    }

    // The free tier allows 20 OCR requests a minute: pages are sent at most one every 3.1 s, and a "too many
    // requests" or "busy" answer is retried after the wait the server asks for (or 5, 10, 20, 40 s).
    private static readonly object Pace = new();
    private static DateTime _last = DateTime.MinValue;
    public static TimeSpan MinInterval = TimeSpan.FromSeconds(3.1);

    private static void WaitTurn(CancellationToken cancel)
    {
        lock (Pace)
        {
            var wait = _last + MinInterval - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) Task.Delay(wait, cancel).Wait(cancel);
            _last = DateTime.UtcNow;
        }
    }

    /// <summary>The current prompt: the one OcrUpdater downloaded and verified, else the copy built in.</summary>
    public static string Prompt(string figureLanguage) => (OcrUpdater.VerifiedPrompt() ?? EmbeddedPrompt()).Replace("{figure_language}", figureLanguage);

    public static string EmbeddedPrompt()
    {
        // The exact Typhoon OCR v1.5 prompt (Apache-2.0, SCB 10X; see data/ocr/NOTICE.md), embedded in the assembly.
        using var s = typeof(TyphoonOcr).Assembly.GetManifestResourceStream("ThaiBraille.Core.typhoon-ocr-prompt.txt")
            ?? throw new FileNotFoundException("typhoon-ocr-prompt.txt");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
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
        var payload = body.ToJsonString();
        string json = "";
        for (int attempt = 0; ; attempt++)
        {
            if (_url.StartsWith(DefaultUrl, StringComparison.OrdinalIgnoreCase)) WaitTurn(cancel);
            using var req = new HttpRequestMessage(HttpMethod.Post, _url + "/chat/completions")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            if (_key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
            using var resp = Http.Send(req, cancel);
            json = resp.Content.ReadAsStringAsync(cancel).GetAwaiter().GetResult();
            int code = (int)resp.StatusCode;
            if (resp.IsSuccessStatusCode) break;
            if ((code == 429 || code == 502 || code == 503 || code == 504) && attempt < 4)
            {
                var delay = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5 << attempt);
                Task.Delay(delay, cancel).Wait(cancel);
                continue;
            }
            throw new InvalidOperationException(code switch
            {
                401 or 403 => "Typhoon OCR ไม่รับ API key นี้ (" + code + ") — ตรวจว่าคัดลอก key ครบ และยังไม่ถูกลบที่ playground.opentyphoon.ai",
                404 => $"Typhoon OCR ไม่รู้จักโมเดล \"{_model}\" หรือที่อยู่เซิร์ฟเวอร์ (404) — กด \"ทดสอบการเชื่อมต่อ\" เพื่อดูโมเดลที่ใช้ได้",
                429 => "Typhoon OCR: ส่งคำขอถี่เกินโควตา (429) — รอสักครู่แล้วลองใหม่",
                _ => $"Typhoon OCR ตอบกลับ {code}: {Short(json)}",
            });
        }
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

    /// <summary>tessdata folder kept up to date by OcrUpdater (best models), used when it has the languages.</summary>
    public static string? TessdataDir(string langs)
    {
        var dir = OcrUpdater.TessdataDir;
        foreach (var l in langs.Split('+')) if (!File.Exists(Path.Combine(dir, l + ".traineddata"))) return null;
        return dir;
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
            var args = new List<string> { tmp, "stdout", "-l", _langs, "--psm", "3" };
            if (TessdataDir(_langs) is string td) { args.Add("--tessdata-dir"); args.Add(td); }
            args.Add("-c"); args.Add("tessedit_create_tsv=1");   // word boxes: spaces and stray marks judged from geometry
            args.Add("-c"); args.Add("tessedit_create_txt=0");
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(300_000)) { try { p.Kill(true); } catch { } throw new TimeoutException("Tesseract ใช้เวลานานเกินไป"); }
            if (p.ExitCode != 0) throw new InvalidOperationException("Tesseract: " + err.Result.Trim());
            return OcrText.FromTesseractTsv(outp);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }
}

public static class OcrText
{
    private sealed class Word { public int Block, Par, Line, Left, Top, Width, Height; public double Conf; public string Text = ""; }

    /// <summary>
    /// Rebuilds text from Tesseract TSV word boxes (one box per Thai glyph cluster, per Latin word):
    ///  - rows whose boxes are much shorter than the text (tone marks and upper vowels read as a line) are dropped;
    ///  - gaps between Thai boxes ≥ 0.55 × line height are spaces (U+2002, certain), 0.42–0.55 uncertain (U+2009,
    ///    joined: real Thai spaces measure wider),
    ///    smaller ones nothing; next to Latin or digits ≥ 0.3 is a space. ThaiRepair settles the uncertain ones;
    ///  - lines of a paragraph join (Thai to Thai without a space); a paragraph that Tesseract cut at noise is rejoined
    ///    when its previous line reached the right margin.
    /// Thresholds were measured on Thai pages at 150 dpi (PNG, JPEG) and 300 dpi.
    /// </summary>
    public static double? Otsu(List<double> xs)
    {
        if (xs.Count < 8) return null;
        var v = xs.OrderBy(x => x).ToArray();
        double best = -1, at = 0, total = v.Sum();
        double sumLeft = 0;
        for (int i = 1; i < v.Length; i++)
        {
            sumLeft += v[i - 1];
            double w0 = i, w1 = v.Length - i, m0 = sumLeft / w0, m1 = (total - sumLeft) / w1;
            double between = w0 * w1 * (m0 - m1) * (m0 - m1);
            if (between > best) { best = between; at = (v[i - 1] + v[i]) / 2; }
        }
        return at;
    }

    public static string FromTesseractTsv(string tsv)
    {
        var words = new List<Word>();
        foreach (var row in tsv.Replace("\r", "").Split('\n').Skip(1))
        {
            var f = row.Split('\t');
            if (f.Length < 12 || f[0] != "5" || f[11].Trim().Length == 0) continue;
            int I(int k) => int.TryParse(f[k], out var v) ? v : 0;
            words.Add(new Word
            {
                Block = I(2), Par = I(3), Line = I(4), Left = I(6), Top = I(7), Width = I(8), Height = I(9),
                Conf = double.TryParse(f[10], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c) ? c : 0,
                Text = f[11].Trim(),
            });
        }
        if (words.Count == 0) return "";
        double Median(IEnumerable<double> xs) { var l = xs.OrderBy(x => x).ToList(); return l.Count == 0 ? 0 : l[l.Count / 2]; }
        double docH = Median(words.Select(w => (double)w.Height));
        var lines = words.GroupBy(w => (w.Block, w.Par, w.Line)).Select(g => g.OrderBy(w => w.Left).ToList()).ToList();
        lines = lines.Where(l => Median(l.Select(w => (double)w.Height)) >= 0.6 * docH && l.Any(w => w.Conf > 20)
                                 && !(l.Count <= 4 && l.Average(w => w.Conf) < 60)                 // a few unsure boxes: specks
                                 && !(l.Count <= 4 && l.All(w => w.Text.Length == 1 && !IsThaiConsonant(w.Text[0]) && !char.IsLetter(w.Text[0]))))
                    .ToList();
        if (lines.Count == 0) return "";
        double minLeft = lines.Min(l => l[0].Left);
        var rights = lines.Select(l => (double)l.Max(w => w.Left + w.Width)).OrderBy(x => x).ToList();
        double right = rights[(int)(rights.Count * 0.9)];

        // Space threshold for Thai, measured on real pages (150 dpi PNG/JPEG, 300 dpi): gaps that are not spaces stay
        // ≤ 0.5 × line height, real spaces are 0.57–0.86. Anything from 0.55 up is a space (certain; the dictionary still
        // rejoins it if it splits a word), 0.42–0.55 is uncertain and joined.
        const double certainAt = 0.55, uncertainAt = 0.42;

        string LineText(List<Word> l)
        {
            double h = Math.Max(1, Median(l.Select(w => (double)w.Height)));
            double Gap(int k) => k <= 0 || k >= l.Count ? double.MaxValue : (l[k].Left - (l[k - 1].Left + l[k - 1].Width)) / h;
            // specks: short isolated boxes (dust, stray marks between lines) — not Thai marks, which sit next to their consonant
            var keep = l.Where((w, k) => !((w.Height < 0.55 * h && w.Conf < 95 || w.Height < 0.7 * h && w.Text.Length == 1 && w.Text[0] != 'ๆ' && w.Text[0] != 'ฯ' && !char.IsLetter(w.Text[0]))
                                           && Gap(k) > 0.8 && Gap(k + 1) > 0.8)).ToList();
            if (keep.Count == 0) return "";
            l = keep;
            var sb = new StringBuilder(l[0].Text);
            for (int k = 1; k < l.Count; k++)
            {
                var a = l[k - 1]; var b = l[k];
                double g = Gap(k);
                char ca = a.Text[^1], cb = b.Text[0];
                bool thai = IsThai(ca) && IsThai(cb);
                if (thai) { if (g >= certainAt) sb.Append('\u2002'); else if (g >= uncertainAt) sb.Append('\u2009'); }
                else if (g >= 0.3 && ".,:;!?)]}%\u0E2F\u0E46".IndexOf(cb) < 0 && "([{".IndexOf(ca) < 0) sb.Append(' ');
                sb.Append(b.Text);
            }
            return sb.ToString();
        }

        var paras = new List<StringBuilder>();
        (int, int)? lastKey = null; List<Word>? lastLine = null;
        foreach (var l in lines)
        {
            var key = (l[0].Block, l[0].Par);
            bool continues = lastLine != null && (key == lastKey
                || (lastLine.Max(w => w.Left + w.Width) >= right - 2 * docH && l[0].Left <= minLeft + docH));
            var text = LineText(l);
            if (text.Length == 0) continue;
            if (continues && paras.Count > 0)
            {
                var p = paras[^1];
                if (!(IsThai(p[p.Length - 1]) && IsThai(text[0]))) p.Append(' ');   // Thai lines wrap between words without a space
                p.Append(text);
            }
            else paras.Add(new StringBuilder(text));
            lastKey = key; lastLine = l;
        }
        return string.Join("\n", paras.Select(p => p.ToString().Trim()));
    }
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
        bool hasKey = TyphoonOcr.ResolveKey(apiKey).Length > 0;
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
