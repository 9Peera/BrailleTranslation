using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ThaiBraille.Core.Import.Ocr;

/// <summary>
/// Keeps every OCR engine current. A manifest (data/ocr/engines.json, refreshed weekly in the repository by
/// .github/workflows/ocr-watch.yml) says what is current upstream; this class brings the computer up to it:
///  - Tesseract: downloads the newest "best" Thai and English models into its own tessdata folder (verified with
///    the git blob SHA-1 from the manifest, replaced atomically) and reports when a newer Tesseract program exists;
///  - Typhoon OCR: downloads the current prompt (verified SHA-256), asks the server which Typhoon OCR models it
///    serves and picks the newest one the manifest prefers, and pulls the model again on an Ollama server.
/// Nothing is installed or run from the internet: model and prompt files are data, checked against hashes.
/// </summary>
public static class OcrUpdater
{
    public static readonly string[] ManifestUrls =
    {
        "https://raw.githubusercontent.com/9Peera/BrailleTranslation/main/data/ocr/engines.json",
        "https://raw.githubusercontent.com/9Peera/BrailleTranslation/develop/data/ocr/engines.json",
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static string Root
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("TBS_OCR_HOME");
            if (!string.IsNullOrEmpty(env)) return env;
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(baseDir)) baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return Path.Combine(baseDir, "ThaiBrailleStudio", "ocr");
        }
    }

    public static string TessdataDir => Path.Combine(Root, "tessdata");
    public static string PromptPath => Path.Combine(Root, "prompts", "typhoon-ocr-prompt.txt");
    private static string StatePath => Path.Combine(Root, "state.json");

    public sealed class Report
    {
        public List<string> Updated { get; } = new();
        public List<string> Current { get; } = new();
        public List<string> Notices { get; } = new();
        public List<string> Errors { get; } = new();
        public string ManifestSource = "";
        public override string ToString() =>
            string.Join("\n", Updated.Select(x => "อัปเดต: " + x).Concat(Current.Select(x => "ล่าสุดแล้ว: " + x))
                .Concat(Notices.Select(x => "แจ้ง: " + x)).Concat(Errors.Select(x => "ผิดพลาด: " + x)));
    }

    public sealed class Options
    {
        public bool Tessdata = true;
        public bool Prompt = true;
        public string? TyphoonUrl, TyphoonKey, TyphoonModel, TesseractPath;
        public string? ManifestUrl;
        public bool Offline;   // use the bundled manifest only (tests)
    }

    // ------------------------------------------------------------------ state

    public static JsonObject State()
    {
        try { return JsonNode.Parse(File.ReadAllText(StatePath)) as JsonObject ?? new JsonObject(); }
        catch { return new JsonObject(); }
    }

    private static void SaveState(JsonObject s)
    {
        Directory.CreateDirectory(Root);
        var tmp = StatePath + ".tmp";
        File.WriteAllText(tmp, s.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, StatePath, overwrite: true);
    }

    /// <summary>True when the last check is older than the interval (apps check at most daily, in the background).</summary>
    public static bool Due(TimeSpan interval)
    {
        var last = State()["lastCheck"]?.GetValue<string>();
        return last == null || !DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) || DateTime.UtcNow - t > interval;
    }

    /// <summary>Model chosen by the last update for this server (null = use the configured or default one).</summary>
    public static string? ChosenModel(string? url) => State()["typhoonModel"]?[Key(url)]?.GetValue<string>();

    /// <summary>The downloaded prompt when it still matches the hash it was verified with.</summary>
    public static string? VerifiedPrompt()
    {
        try
        {
            var sha = State()["promptSha256"]?.GetValue<string>();
            if (sha == null || !File.Exists(PromptPath)) return null;
            var bytes = File.ReadAllBytes(PromptPath);
            return Hex(SHA256.HashData(bytes)) == sha ? Encoding.UTF8.GetString(bytes) : null;
        }
        catch { return null; }
    }

    private static string Key(string? url) => string.IsNullOrWhiteSpace(url) ? TyphoonOcr.DefaultUrl : url!.TrimEnd('/');

    /// <summary>
    /// Checks a Typhoon connection without OCR'ing anything: the key is accepted and the server lists its models.
    /// Returns (ok, message, models).
    /// </summary>
    public static (bool Ok, string Message, List<string> Models) TestTyphoon(string? url, string? apiKey, string? model)
    {
        var baseUrl = Key(url);
        var key = TyphoonOcr.ResolveKey(apiKey);
        bool hosted = baseUrl.StartsWith(TyphoonOcr.DefaultUrl, StringComparison.OrdinalIgnoreCase);
        if (hosted && key.Length == 0) return (false, "ยังไม่ได้ใส่ API key ของ opentyphoon.ai", new List<string>());
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
            if (key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var resp = Http.Send(req, cts.Token);
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            int code = (int)resp.StatusCode;
            if (code == 401 || code == 403) return (false, $"เซิร์ฟเวอร์ไม่รับ API key นี้ ({code}) — คัดลอก key ใหม่จาก playground.opentyphoon.ai", new List<string>());
            if (!resp.IsSuccessStatusCode) return (false, $"เซิร์ฟเวอร์ตอบกลับ {code}", new List<string>());
            var ids = (JsonNode.Parse(body)?["data"] as JsonArray)?.Select(x => x?["id"]?.GetValue<string>()).Where(x => x != null).Cast<string>().ToList() ?? new List<string>();
            var ocr = ids.Where(i => i.Contains("ocr", StringComparison.OrdinalIgnoreCase)).ToList();
            if (ocr.Count == 0) return (false, "เชื่อมต่อได้ แต่เซิร์ฟเวอร์นี้ไม่มีโมเดล OCR (มี: " + string.Join(", ", ids.Take(6)) + ")", ids);
            var use = !string.IsNullOrWhiteSpace(model) && ids.Contains(model!) ? model! : ocr[0];
            var note = !string.IsNullOrWhiteSpace(model) && !ids.Contains(model!) ? $" (ไม่มีโมเดล \"{model}\" จะใช้ {use} แทน)" : "";
            return (true, $"เชื่อมต่อ Typhoon OCR ได้ — โมเดลที่ใช้ได้: {string.Join(", ", ocr)}{note}", ids);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return (false, "ติดต่อเซิร์ฟเวอร์ไม่ได้: " + ex.GetBaseException().Message + " — ตรวจอินเทอร์เน็ต หรือที่อยู่เซิร์ฟเวอร์", new List<string>());
        }
    }

    // ------------------------------------------------------------------ manifest

    public static JsonObject BundledManifest() =>
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(DataPaths.Root, "ocr", "engines.json")))!;

    public static JsonObject FetchManifest(Options o, Report r)
    {
        if (!o.Offline)
            foreach (var url in o.ManifestUrl != null ? new[] { o.ManifestUrl } : ManifestUrls)
            {
                try
                {
                    var json = Http.GetStringAsync(url).GetAwaiter().GetResult();
                    if (JsonNode.Parse(json) is JsonObject m && m["schema"]?.GetValue<int>() == 1) { r.ManifestSource = url; return m; }
                }
                catch { }
            }
        r.ManifestSource = "bundled";
        return BundledManifest();
    }

    // ------------------------------------------------------------------ update

    public static Report Update(Options o, CancellationToken cancel = default)
    {
        var r = new Report();
        var manifest = FetchManifest(o, r);
        var state = State();
        if (o.Tessdata) try { Tessdata(manifest, state, r, o, cancel); } catch (Exception ex) { r.Errors.Add("Tesseract models: " + ex.Message); }
        try { TesseractProgram(manifest, r, o); } catch (Exception ex) { r.Errors.Add("Tesseract: " + ex.Message); }
        if (o.Prompt) try { Prompt(manifest, state, r, o, cancel); } catch (Exception ex) { r.Errors.Add("Typhoon prompt: " + ex.Message); }
        try { TyphoonModels(manifest, state, r, o, cancel); } catch (Exception ex) { r.Errors.Add("Typhoon models: " + ex.Message); }
        state["lastCheck"] = DateTime.UtcNow.ToString("o");
        state["manifestChecked"] = manifest["checked"]?.GetValue<string>();
        SaveState(state);
        return r;
    }

    /// <summary>Git blob SHA-1, as GitHub reports for files ("blob {size}\0" + content).</summary>
    public static string GitBlobSha(byte[] data)
    {
        var head = Encoding.ASCII.GetBytes("blob " + data.Length + "\0");
        var all = new byte[head.Length + data.Length];
        head.CopyTo(all, 0); data.CopyTo(all, head.Length);
        return Hex(SHA1.HashData(all));
    }

    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    private static void Tessdata(JsonObject m, JsonObject state, Report r, Options o, CancellationToken cancel)
    {
        var td = m["tesseract"]?["tessdata"] as JsonObject;
        if (td == null) return;
        var repo = td["repo"]!.GetValue<string>(); var branch = td["branch"]?.GetValue<string>() ?? "main";
        var have = state["tessdata"] as JsonObject ?? new JsonObject();
        Directory.CreateDirectory(TessdataDir);
        foreach (var (file, info) in (JsonObject)td["files"]!)
        {
            var sha = info!["sha"]!.GetValue<string>();
            var dest = Path.Combine(TessdataDir, file);
            if (File.Exists(dest) && have[file]?.GetValue<string>() == sha) { r.Current.Add("Tesseract " + file); continue; }
            if (File.Exists(dest) && GitBlobSha(File.ReadAllBytes(dest)) == sha) { have[file] = sha; r.Current.Add("Tesseract " + file); continue; }
            if (o.Offline) { r.Notices.Add("Tesseract " + file + " ต้องดาวน์โหลด"); continue; }
            var url = $"https://raw.githubusercontent.com/{repo}/{branch}/{file}";
            var data = Http.GetByteArrayAsync(url, cancel).GetAwaiter().GetResult();
            if (GitBlobSha(data) != sha) throw new InvalidDataException(file + ": ไฟล์ที่ดาวน์โหลดไม่ตรงกับ SHA ใน manifest");
            var tmp = dest + ".download";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, dest, overwrite: true);
            have[file] = sha;
            r.Updated.Add($"Tesseract {file} ({data.Length / 1048576.0:F1} MB, {repo})");
        }
        state["tessdata"] = have;
    }

    public static string? TesseractVersion(string? exe)
    {
        exe ??= TesseractOcr.Find();
        if (exe == null) return null;
        var psi = new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(10000);
        var mm = System.Text.RegularExpressions.Regex.Match(text, @"tesseract\s+v?(\d+\.\d+\.\d+)");
        return mm.Success ? mm.Groups[1].Value : null;
    }

    public static int CompareVersions(string a, string b)
    {
        int[] P(string v) => System.Text.RegularExpressions.Regex.Matches(v, @"\d+").Select(x => int.Parse(x.Value)).Take(3).ToArray();
        var x = P(a); var y = P(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int u = i < x.Length ? x[i] : 0, v = i < y.Length ? y[i] : 0;
            if (u != v) return u.CompareTo(v);
        }
        return 0;
    }

    private static void TesseractProgram(JsonObject m, Report r, Options o)
    {
        var installed = TesseractVersion(o.TesseractPath);
        var rel = (OperatingSystem.IsWindows() ? m["tesseract"]?["windows"] : null) ?? m["tesseract"]?["release"];
        var latest = rel?["version"]?.GetValue<string>();
        if (installed == null) { r.Notices.Add("ยังไม่ได้ติดตั้ง Tesseract" + (rel?["url"] is JsonNode u ? " — ดาวน์โหลด: " + u.GetValue<string>() : "")); return; }
        if (latest != null && CompareVersions(installed, latest) < 0)
            r.Notices.Add($"Tesseract {installed} มีรุ่นใหม่ {latest}: {rel!["url"]?.GetValue<string>()}");
        else r.Current.Add("Tesseract " + installed);
    }

    private static void Prompt(JsonObject m, JsonObject state, Report r, Options o, CancellationToken cancel)
    {
        var pr = m["typhoon"]?["prompt"] as JsonObject;
        if (pr == null) return;
        var sha = pr["sha256"]!.GetValue<string>();
        var embeddedSha = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(TyphoonOcr.EmbeddedPrompt())));
        if (sha == embeddedSha || state["promptSha256"]?.GetValue<string>() == sha && VerifiedPrompt() != null)
        { r.Current.Add("Typhoon OCR prompt " + pr["name"]?.GetValue<string>()); return; }
        if (o.Offline) { r.Notices.Add("Typhoon OCR prompt ใหม่ต้องดาวน์โหลด"); return; }
        var data = Http.GetByteArrayAsync(pr["url"]!.GetValue<string>(), cancel).GetAwaiter().GetResult();
        if (Hex(SHA256.HashData(data)) != sha) throw new InvalidDataException("prompt ที่ดาวน์โหลดไม่ตรงกับ SHA-256 ใน manifest");
        Directory.CreateDirectory(Path.GetDirectoryName(PromptPath)!);
        File.WriteAllBytes(PromptPath + ".download", data);
        File.Move(PromptPath + ".download", PromptPath, overwrite: true);
        state["promptSha256"] = sha;
        r.Updated.Add("Typhoon OCR prompt " + pr["name"]?.GetValue<string>());
    }

    private static void TyphoonModels(JsonObject m, JsonObject state, Report r, Options o, CancellationToken cancel)
    {
        bool hosted = string.IsNullOrWhiteSpace(o.TyphoonUrl) || o.TyphoonUrl!.StartsWith(TyphoonOcr.DefaultUrl, StringComparison.OrdinalIgnoreCase);
        var key = TyphoonOcr.ResolveKey(o.TyphoonKey);
        if (o.Offline || (hosted && string.IsNullOrEmpty(key))) return;   // Typhoon not set up
        var baseUrl = Key(o.TyphoonUrl);
        var prefer = (m["typhoon"]?["models"]?[hosted ? "api" : "ollama"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToList() ?? new List<string>();
        if (!hosted) prefer.AddRange((m["typhoon"]?["models"]?["api"] as JsonArray)?.Select(x => x!.GetValue<string>()) ?? Array.Empty<string>());

        // Ollama: pull the configured model again so the local copy matches the registry
        bool ollama = !hosted && (baseUrl.Contains(":11434") || baseUrl.Contains("ollama", StringComparison.OrdinalIgnoreCase));
        if (ollama && !string.IsNullOrWhiteSpace(o.TyphoonModel))
        {
            var root = baseUrl.EndsWith("/v1") ? baseUrl[..^3] : baseUrl;
            using var pull = new HttpRequestMessage(HttpMethod.Post, root + "/api/pull")
            { Content = new StringContent(new JsonObject { ["model"] = o.TyphoonModel, ["stream"] = false }.ToJsonString(), Encoding.UTF8, "application/json") };
            using var pr = Http.Send(pull, cancel);
            var status = JsonNode.Parse(pr.Content.ReadAsStringAsync(cancel).GetAwaiter().GetResult())?["status"]?.GetValue<string>();
            if (pr.IsSuccessStatusCode) r.Updated.Add($"Ollama {o.TyphoonModel}: {status}");
            else r.Errors.Add($"Ollama pull {o.TyphoonModel}: {(int)pr.StatusCode}");
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
        if (!string.IsNullOrEmpty(key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var resp = Http.Send(req, cancel);
        if (!resp.IsSuccessStatusCode) { r.Errors.Add($"Typhoon /models {(int)resp.StatusCode}"); return; }
        var ids = (JsonNode.Parse(resp.Content.ReadAsStringAsync(cancel).GetAwaiter().GetResult())?["data"] as JsonArray)?
            .Select(x => x?["id"]?.GetValue<string>()).Where(x => x != null).Cast<string>().ToList() ?? new List<string>();
        var ocrIds = ids.Where(i => i.Contains("ocr", StringComparison.OrdinalIgnoreCase)).ToList();
        string? chosen = null;
        if (!string.IsNullOrWhiteSpace(o.TyphoonModel) && ids.Contains(o.TyphoonModel!)) chosen = o.TyphoonModel;
        chosen ??= prefer.FirstOrDefault(p => ids.Contains(p)) ?? ocrIds.OrderByDescending(x => x, StringComparer.Ordinal).FirstOrDefault();
        if (chosen == null) { r.Errors.Add("เซิร์ฟเวอร์ไม่มีโมเดล Typhoon OCR (มี: " + string.Join(", ", ids.Take(8)) + ")"); return; }
        var models = state["typhoonModel"] as JsonObject ?? new JsonObject();
        var old = models[baseUrl]?.GetValue<string>();
        models[baseUrl] = chosen;
        state["typhoonModel"] = models;
        if (old != chosen) r.Updated.Add($"Typhoon OCR ใช้โมเดล {chosen}" + (old != null ? $" (เดิม {old})" : ""));
        else r.Current.Add("Typhoon OCR " + chosen);
    }
}
