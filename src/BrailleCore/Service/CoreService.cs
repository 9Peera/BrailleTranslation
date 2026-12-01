using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThaiBraille.Core.Corrections;
using ThaiBraille.Core.Formatting;
using ThaiBraille.Core.Native;
using ThaiBraille.Core.Output;
using ThaiBraille.Core.Segmentation;
using ThaiBraille.Core.Translation;

namespace ThaiBraille.Core.Service;

/// <summary>
/// Local BrailleCore service (design doc section 4): JSON-RPC 2.0, one JSON message per line (UTF-8).
/// Transports: a per-user named pipe (Word add-in, Notepad++ plugin, NVDA add-on) or stdin/stdout.
/// All source offsets in responses are indices into the text the client sent (UTF-16 code units).
/// </summary>
public sealed class CoreService : IDisposable
{
    public const int ProtocolVersion = 1;
    private readonly ThaiSegmenter _segmenter;
    private readonly CorrectionStore? _userRules;
    private readonly CancellationTokenSource _stop = new();

    public CoreService(ThaiSegmenter segmenter, string? userRulesPath)
    {
        _segmenter = segmenter;
        if (userRulesPath is not null) _userRules = new CorrectionStore(userRulesPath);
    }

    /// <summary>Per-user pipe name, so sessions of different users never share a service.</summary>
    public static string DefaultPipeName => $"ThaiBrailleStudio.Core.{Environment.UserName}";

    public CancellationToken Stopping => _stop.Token;

    // ---------------- transports ----------------

    public async Task ServePipeAsync(string pipeName, Action<string>? log = null)
    {
        var clients = new List<Task>();
        while (!_stop.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await server.WaitForConnectionAsync(_stop.Token); }
            catch (OperationCanceledException) { await server.DisposeAsync(); break; }
            log?.Invoke("client connected");
            clients.Add(Task.Run(async () =>
            {
                await using (server) await ServeStreamAsync(server, server);
                log?.Invoke("client disconnected");
            }));
            clients.RemoveAll(t => t.IsCompleted);
        }
        await Task.WhenAll(clients);
    }

    public async Task ServeStreamAsync(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), false, 1 << 16, leaveOpen: true);
        var writer = new StreamWriter(output, new UTF8Encoding(false), 1 << 16, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        while (!_stop.IsCancellationRequested)
        {
            string? line;
            try { line = await reader.ReadLineAsync(_stop.Token); }
            catch (OperationCanceledException) { break; }
            catch (IOException) { break; }
            if (line is null) break;
            if (line.Length == 0) continue;
            var response = Handle(line);
            try { await writer.WriteLineAsync(response); }
            catch (IOException) { break; }
        }
    }

    // ---------------- dispatch ----------------

    /// <summary>Handles one JSON-RPC request line and returns the response line.</summary>
    public string Handle(string requestLine)
    {
        JsonNode? id = null;
        try
        {
            var req = JsonNode.Parse(requestLine) as JsonObject ?? throw new RpcException(-32600, "Invalid request");
            id = req["id"]?.DeepClone();
            var method = req["method"]?.GetValue<string>() ?? throw new RpcException(-32600, "Missing method");
            var p = req["params"] as JsonObject ?? new JsonObject();
            JsonNode? result = method switch
            {
                "info" => Info(),
                "segment" => Segment(p),
                "import" => Import(p),
                "ocr.update" => OcrUpdate(p),
                "report.build" => ReportBuild(p),
                "log.error" => LogError(p),
                "ocr.test" => OcrTest(p),
                "ocr.setKey" => OcrSetKey(p),
                "text.repair" => TextRepair(p),
                "backtranslate" => BackTranslate(p),
                "tables" => Tables(),
                "graphic.cells" => GraphicCells(p),
                "graphic.page" => GraphicPage(p),
                "translate" => Translate(p),
                "rules.add" => RulesAdd(p),
                "rules.addBack" => RulesAddBack(p),
                "rules.export" => RulesExport(p),
                "rules.import" => RulesImport(p),
                "team.status" => TeamStatus(p),
                "team.list" => new JsonArray(Team(p).Approved().Select(r => (JsonNode)RuleJson(r)).ToArray()),
                "team.propose" => TeamPropose(p),
                "team.proposals" => TeamProposals(p),
                "team.decide" => TeamDecide(p),
                "team.remove" => new JsonObject { ["removed"] = Team(p).Remove(RuleFrom(p)) },
                "rules.list" => RulesList(p),
                "rules.disable" => RulesSetStatus(p, RuleStatus.Disabled),
                "rules.approve" => RulesSetStatus(p, RuleStatus.Active),
                "rules.check" => RulesCheck(p),
                "cells.fromDots" => new JsonObject { ["cells"] = BrailleCells.FromDots(Str(p, "dots")) },
                "cells.toDots" => new JsonObject { ["dots"] = BrailleCells.ToDots(Str(p, "cells")) },
                "cells.chord" => Chord(p),
                "shutdown" => Shutdown(),
                _ => throw new RpcException(-32601, $"Method not found: {method}"),
            };
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(Json);
        }
        catch (Exception ex)
        {
            try
            {
                var m = (JsonNode.Parse(requestLine) as JsonObject)?["method"]?.GetValue<string>() ?? "?";
                if (ex is not RpcException) ThaiBraille.Core.Diagnostics.ErrorLog.Write("service " + m, ex.GetBaseException().Message, ex is ArgumentException ? null : ex);
            }
            catch { }
            var (code, msg) = ex switch
            {
                RpcException r => (r.Code, r.Message),
                JsonException => (-32700, "Parse error: " + ex.Message),
                ArgumentException or FormatException or KeyNotFoundException => (-32602, ex.Message),
                _ => (-32000, ex.GetBaseException().Message),
            };
            return new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = id,
                ["error"] = new JsonObject { ["code"] = code, ["message"] = msg },
            }.ToJsonString(Json);
        }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ---------------- methods ----------------

    private JsonNode Info() => new JsonObject
    {
        ["protocol"] = ProtocolVersion,
        ["version"] = typeof(CoreService).Assembly.GetName().Version?.ToString(),
        ["liblouis"] = Louis.Version,
        ["widechar"] = Louis.WidecharSize,
        ["tables"] = new JsonArray(ThaiBraille.Core.Translation.TableCatalog.All.Select(t => (JsonNode)t.File).ToArray()),
        ["words"] = _segmenter.Words.Count,
        ["userRules"] = _userRules?.Path,
    };

    /// <summary>
    /// import {path, ocr?:{engine:"none|auto|typhoon|tesseract", url, model, apiKey, tesseract, langs, force}}
    /// → {title, format, text, warnings[], ocrPages[], unreadPages[], pageCount}. text is translator input with
    /// Markdown headings (translate it with profile.markdown = true).
    /// </summary>
    private JsonNode Import(JsonObject p)
    {
        var path = Str(p, "path");
        if (!File.Exists(path) && !Directory.Exists(path)) throw new ArgumentException("ไม่พบไฟล์: " + path);
        var o = p["ocr"] as JsonObject;
        string? S(string k) => o?[k]?.GetValue<string>();
        var engine = ThaiBraille.Core.Import.Ocr.OcrFactory.Create(S("engine") ?? "none", S("url"), S("model"), S("apiKey"), S("tesseract"), S("langs"));
        var doc = ThaiBraille.Core.Import.DocumentImporter.Import(path, new ThaiBraille.Core.Import.ImportOptions
        {
            Ocr = engine, ForceOcr = o?["force"]?.GetValue<bool>() ?? false,
        });
        return new JsonObject
        {
            ["title"] = doc.Title, ["format"] = doc.Format, ["text"] = doc.Text, ["pageCount"] = doc.PageCount,
            ["warnings"] = new JsonArray(doc.Warnings.Select(w => (JsonNode)w).ToArray()),
            ["ocrPages"] = new JsonArray(doc.OcrPages.Select(n => (JsonNode)n).ToArray()),
            ["unreadPages"] = new JsonArray(doc.UnreadPages.Select(n => (JsonNode)n).ToArray()),
        };
    }

    /// <summary>ocr.update {url?, apiKey?, model?, tesseract?} → {updated[], current[], notices[], errors[], manifest}</summary>
    private JsonNode OcrUpdate(JsonObject p)
    {
        string? S(string k) => p[k]?.GetValue<string>();
        if ((p["ifDue"]?.GetValue<bool>() ?? false) && !ThaiBraille.Core.Import.Ocr.OcrUpdater.Due(TimeSpan.FromDays(1)))
            return new JsonObject { ["skipped"] = true };
        var r = ThaiBraille.Core.Import.Ocr.OcrUpdater.Update(new ThaiBraille.Core.Import.Ocr.OcrUpdater.Options
        {
            TyphoonUrl = S("url"), TyphoonKey = S("apiKey"), TyphoonModel = S("model"), TesseractPath = S("tesseract"),
            Offline = p["offline"]?.GetValue<bool>() ?? false,
        });
        JsonArray A(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode)x).ToArray());
        return new JsonObject { ["updated"] = A(r.Updated), ["current"] = A(r.Current), ["notices"] = A(r.Notices), ["errors"] = A(r.Errors), ["manifest"] = r.ManifestSource };
    }

    /// <summary>rules.addBack {cells, text, table}: remember how a word in braille is read back (Thai ↔ English).</summary>
    private JsonNode RulesAddBack(JsonObject p)
    {
        var table = p["table"]?.GetValue<string>() ?? "th-g1.utb";
        var rule = Store().Add(new CorrectionRule
        {
            Kind = RuleKind.Back, Source = Str(p, "cells").Trim('\u2800', ' '), Result = Str(p, "text").Trim(), Table = table,
            TableVersion = Louis.Version, Note = "reading back",
        });
        return new JsonObject { ["id"] = rule.Id };
    }

    private static bool KnownTable(string t) => ThaiBraille.Core.Translation.TableCatalog.Find(t) is not null;

    /// <summary>backtranslate {cells | path, table?} → {text} (Markdown headings when reading a file).</summary>
    private JsonNode BackTranslate(JsonObject p)
    {
        var table = p["table"]?.GetValue<string>() ?? "th-g1.utb";
        if (!KnownTable(table)) throw new ArgumentException($"Unknown table '{table}' (see the tables method)");
        var bt = ThaiBraille.Core.Translation.BackTranslator.For(ThaiBraille.Core.Translation.TableCatalog.Loadable(table), ThaiSegmenter.LoadDefault());
        var path = p["path"]?.GetValue<string>();
        // remembered readings: reading-back rules of this table (user store)
        var rules = (_userRules?.All() ?? new List<CorrectionRule>()).Where(r => r.Kind == RuleKind.Back && r.AppliesTo(table))
            .GroupBy(r => r.Source).ToDictionary(g => g.Key, g => g.Last().Result);
        ThaiBraille.Core.Output.BrailleReader.BackFile res;
        if (path != null)
        {
            if (!File.Exists(path)) throw new ArgumentException("ไม่พบไฟล์: " + path);
            res = ThaiBraille.Core.Output.BrailleReader.ReadBack(path, bt, rules);
        }
        else
        {
            var d = bt.DecodeDetailed(Str(p, "cells"), rules);
            res = new ThaiBraille.Core.Output.BrailleReader.BackFile(d.Text, d.Reviews, 0, 0);
        }
        return new JsonObject
        {
            ["text"] = res.Text,
            ["fromSource"] = res.FromSource, ["lines"] = res.Lines,
            // words that read both as Thai and as English: the reading chosen and the other one
            ["review"] = new JsonArray(res.Reviews.Select(r => (JsonNode)new JsonObject
            {
                ["cells"] = r.Cells, ["text"] = r.Text, ["alternative"] = r.Alternative, ["english"] = r.English,
            }).ToArray()),
        };
    }

    private static BookOptions ParseBook(JsonObject b)
    {
        string? S(string k) => b[k]?.GetValue<string>() is string v && v.Trim().Length > 0 ? v.Trim() : null;
        return new BookOptions
        {
            Cover = b["cover"]?.GetValue<bool>() ?? false,
            Contents = b["contents"]?.GetValue<bool>() ?? false,
            ContentsLevels = Math.Clamp(b["contentsLevels"]?.GetValue<int>() ?? 2, 1, 3),
            VolumePages = Math.Clamp(b["volumePages"]?.GetValue<int>() ?? 0, 0, 1000),
            RestartNumbers = b["restartNumbers"]?.GetValue<bool>() ?? false,
            PrelimPrefix = S("prelimPrefix") ?? "ก",
            Title = S("title"), Author = S("author"), Producer = S("producer"), Transcriber = S("transcriber"),
            Proofreader = S("proofreader"), Year = S("year"), Note = S("note"),
        };
    }

    private static ThaiBraille.Core.Graphics.TactileOptions GraphicOptions(JsonObject p) => new()
    {
        Mode = Enum.Parse<ThaiBraille.Core.Graphics.TactileMode>(p["mode"]?.GetValue<string>() ?? "Auto", true),
        Threshold = p["threshold"]?.GetValue<int>(),
        Invert = p["invert"]?.GetValue<bool>() ?? false,
        Thicken = Math.Clamp(p["thicken"]?.GetValue<int>() ?? 0, 0, 5),
        MinSpeck = Math.Clamp(p["minSpeck"]?.GetValue<int>() ?? 2, 0, 50),
        Crop = p["crop"]?.GetValue<bool>() ?? true,
    };

    private static ThaiBraille.Core.Graphics.GrayImage GraphicImage(JsonObject p)
    {
        var path = Str(p, "path");
        if (!File.Exists(path)) throw new ArgumentException("ไม่พบไฟล์ภาพ: " + path);
        return ThaiBraille.Core.Graphics.GrayImage.Load(path);
    }

    /// <summary>graphic.cells {path, cells, lines, dots 6|8, mode, threshold, invert, thicken, minSpeck, preview?}
    /// → {lines, description, threshold}: a picture as braille cells, for any embosser or a BRF file.</summary>
    private static JsonNode GraphicCells(JsonObject p)
    {
        var img = GraphicImage(p);
        var o = GraphicOptions(p);
        int cells = Math.Clamp(p["cells"]?.GetValue<int>() ?? 30, 4, 200), lines = Math.Clamp(p["lines"]?.GetValue<int>() ?? 20, 2, 200);
        bool eight = (p["dots"]?.GetValue<int>() ?? 6) == 8;
        var rows = ThaiBraille.Core.Graphics.TactileGraphic.ToCells(img, o, cells, lines, eight);
        var grid = ThaiBraille.Core.Graphics.TactileGraphic.ToDots(img, o, cells * 2, lines * (eight ? 4 : 3), 3.1, 10.0 / (eight ? 4 : 3));
        if (p["preview"]?.GetValue<string>() is string prev) grid.ToImage(6).SavePng(prev);
        ThaiBraille.Core.Graphics.TactileGraphic.Binarize(img, o, out var t);
        return new JsonObject
        {
            ["lines"] = new JsonArray(rows.Select(r => (JsonNode)r).ToArray()),
            ["description"] = $"ภาพอักษรเบรลล์ {cells} ตัวอักษร × {rows.Count} บรรทัด: " + ThaiBraille.Core.Graphics.TactileGraphic.Describe(grid),
            ["threshold"] = t,
        };
    }

    /// <summary>graphic.page {path | test, title?, profile?, widthMm, heightMm, marginMm, pitchMm, options…, preview?}
    /// → {dots: [[x, y, braille 0/1] mm], widthMm, heightMm, description}: a high-resolution page for the printer driver.</summary>
    private JsonNode GraphicPage(JsonObject p)
    {
        double W = p["widthMm"]?.GetValue<double>() ?? 210, H = p["heightMm"]?.GetValue<double>() ?? 297;
        double pitch = Math.Clamp(p["pitchMm"]?.GetValue<double>() ?? 2.0, 1.0, 5.0);
        double margin = Math.Clamp(p["marginMm"]?.GetValue<double>() ?? 12.7, 0, 50);
        if (W < 50 || H < 50 || W > 600 || H > 600) throw new ArgumentException("ขนาดกระดาษต้องอยู่ระหว่าง 50–600 มม.");
        string TitleCells(string text)
        {
            var e = Engine(p["profile"] as JsonObject);
            int across = (int)Math.Floor((W - 2 * margin) / ThaiBraille.Core.Graphics.TactilePage.CellMm);
            return string.Join("\n", e.HeaderLines(text.Trim(), Math.Max(4, across)));
        }
        var title = p["title"]?.GetValue<string>();
        ThaiBraille.Core.Graphics.TactilePage page;
        string description;
        if (p["test"]?.GetValue<bool>() == true)
        {
            page = ThaiBraille.Core.Graphics.TactilePage.Test(TitleCells(string.IsNullOrWhiteSpace(title) ? "หน้าทดสอบภาพนูน" : title), W, H, pitch);
            description = "หน้าทดสอบ: กรอบ เส้นนอน เส้นประ เส้นตั้ง เส้นเฉียง วงกลม สี่เหลี่ยมทึบ และไม้บรรทัด 5 ซม. (ขีดทุก 1 ซม.)";
        }
        else
        {
            page = new ThaiBraille.Core.Graphics.TactilePage { WidthMm = W, HeightMm = H, PitchMm = pitch, MarginMm = margin };
            double top = string.IsNullOrWhiteSpace(title) ? margin : page.AddBraille(TitleCells(title!), margin, margin) + 2;
            var (gw, gh) = page.GridSize(top);
            var grid = ThaiBraille.Core.Graphics.TactileGraphic.ToDots(GraphicImage(p), GraphicOptions(p), gw, gh);
            page.AddGrid(grid, margin, top);
            description = ThaiBraille.Core.Graphics.TactileGraphic.Describe(grid, pitch);
        }
        if (p["preview"]?.GetValue<string>() is string prev)
        {
            const double px = 4;   // pixels per mm
            var img = new ThaiBraille.Core.Graphics.GrayImage((int)(W * px), (int)(H * px));
            foreach (var d in page.Dots)
                for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
                {
                    int x = (int)(d.X * px) + dx, y = (int)(d.Y * px) + dy;
                    if (dx * dx + dy * dy <= 5 && x >= 0 && y >= 0 && x < img.Width && y < img.Height) img[x, y] = d.Braille ? (byte)90 : (byte)0;
                }
            img.SavePng(prev);
        }
        var dots = new JsonArray();
        foreach (var d in page.Dots) dots.Add(new JsonArray(Math.Round(d.X, 2), Math.Round(d.Y, 2), d.Braille ? 1 : 0));
        return new JsonObject { ["dots"] = dots, ["widthMm"] = W, ["heightMm"] = H, ["description"] = description, ["count"] = page.Dots.Count };
    }

    /// <summary>"table" (a file), or "thaiGrade" + "english" (g1 + ueb-g2 → th-g1-ueb-g2.ctb).</summary>
    private static string? TableOf(JsonObject pr)
    {
        if (pr["table"]?.GetValue<string>() is string t) return t;
        if (pr["thaiGrade"]?.GetValue<string>() is string g)
            return ThaiBraille.Core.Translation.TableCatalog.ThaiWith(g, pr["english"]?.GetValue<string>());
        return null;
    }

    /// <summary>tables {} → every table offered, with Thai names, grouped for a settings list.</summary>
    private static JsonNode Tables()
    {
        var arr = new JsonArray();
        foreach (var t in ThaiBraille.Core.Translation.TableCatalog.All)
            arr.Add(new JsonObject
            {
                ["file"] = t.File, ["language"] = t.Language, ["languageName"] = t.LanguageName, ["grade"] = t.GradeName,
                ["name"] = t.DisplayName, ["script"] = t.Script, ["thaiGrade"] = t.ThaiGrade, ["english"] = t.English,
            });
        var eng = new JsonArray();
        foreach (var e in ThaiBraille.Core.Translation.TableCatalog.English) eng.Add(new JsonObject { ["key"] = e.Key, ["name"] = e.Name });
        var th = new JsonArray();
        foreach (var g in ThaiBraille.Core.Translation.TableCatalog.ThaiGrades)
            th.Add(new JsonObject { ["key"] = g.Key, ["name"] = g.Name, ["defaultEnglish"] = g.DefaultEnglish });
        return new JsonObject { ["tables"] = arr, ["thaiGrades"] = th, ["english"] = eng };
    }

    private static FormatRules ParseRules(JsonObject? o)
    {
        if (o is null) return FormatRules.All;
        bool B(string k) => o[k]?.GetValue<bool>() ?? true;
        return new FormatRules
        {
            CollapseSpaces = B("collapseSpaces"), TidyPunctuation = B("tidyPunctuation"), JoinLines = B("joinLines"),
            DetectHeadings = B("detectHeadings"), DetectLists = B("detectLists"), FlushLeftShortLines = B("flushLeftShortLines"),
        };
    }

    /// <summary>
    /// report.build {description, contact?, app?, settings?{}, text?, braille?, profile?} → {subject, body, file,
    /// mailto, gmail, github, to}. Braille is translated from text with the profile when not given.
    /// </summary>
    private JsonNode ReportBuild(JsonObject p)
    {
        var text = p["text"]?.GetValue<string>();
        var braille = p["braille"]?.GetValue<string>();
        string? table = (p["profile"] as JsonObject)?["table"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(braille) && !string.IsNullOrWhiteSpace(text))
        {
            try
            {
                var engine = Engine(p["profile"] as JsonObject);
                table = engine.Profile.Table;
                var r = engine.Translate(text!.Length > 1500 ? text[..1500] : text!);
                braille = string.Join("\n", r.Document.Pages.Take(3).SelectMany(pg => pg.Lines.Select(l => l.ToString().TrimEnd('⠀')))).Trim('\n');
            }
            catch (Exception ex) { braille = "(แปลไม่ได้: " + ex.GetBaseException().Message + ")"; }
        }
        var rep = ThaiBraille.Core.Diagnostics.ProblemReport.Build(p["description"]?.GetValue<string>() ?? "", p["contact"]?.GetValue<string>(),
            p["app"]?.GetValue<string>(), p["settings"] as JsonObject, text, braille, table);
        return new JsonObject
        {
            ["subject"] = rep.Subject, ["body"] = rep.Body, ["file"] = rep.File, ["mailto"] = rep.MailTo,
            ["gmail"] = rep.Gmail, ["github"] = rep.GitHub, ["to"] = ThaiBraille.Core.Diagnostics.ProblemReport.SupportEmail,
        };
    }

    /// <summary>log.error {source, message} — front ends (Word, NVDA) add their errors to the shared log.</summary>
    private JsonNode LogError(JsonObject p)
    {
        ThaiBraille.Core.Diagnostics.ErrorLog.Write(p["source"]?.GetValue<string>() ?? "client", p["message"]?.GetValue<string>() ?? "");
        return new JsonObject { ["ok"] = true };
    }

    /// <summary>ocr.test {url?, apiKey?, model?} → {ok, message, models[]} (the saved key is used when apiKey is absent).</summary>
    private JsonNode OcrTest(JsonObject p)
    {
        var (ok, msg, models) = ThaiBraille.Core.Import.Ocr.OcrUpdater.TestTyphoon(p["url"]?.GetValue<string>(), p["apiKey"]?.GetValue<string>(), p["model"]?.GetValue<string>());
        return new JsonObject { ["ok"] = ok, ["message"] = msg, ["models"] = new JsonArray(models.Select(m => (JsonNode)m).ToArray()) };
    }

    /// <summary>ocr.setKey {key} — saves the Typhoon API key for every program (empty removes it) → {saved}.</summary>
    private JsonNode OcrSetKey(JsonObject p)
    {
        var key = p["key"]?.GetValue<string>() ?? "";
        ThaiBraille.Core.Import.Ocr.SecretStore.SaveTyphoonKey(key);
        return new JsonObject { ["saved"] = key.Trim().Length > 0 };
    }

    private static readonly Lazy<ThaiBraille.Core.Text.ThaiRepair> Repairer = new(() => new ThaiBraille.Core.Text.ThaiRepair(ThaiSegmenter.LoadDefault()));

    /// <summary>text.repair {text, ocr?} → {text, spacesRemoved, marksMoved, marksDropped}</summary>
    private JsonNode TextRepair(JsonObject p)
    {
        var r = Repairer.Value.Repair(Str(p, "text"), p["ocr"]?.GetValue<bool>() ?? false);
        return new JsonObject { ["text"] = r.Text, ["spacesRemoved"] = r.SpacesRemoved, ["marksMoved"] = r.MarksMoved, ["marksDropped"] = r.MarksDropped };
    }

    private JsonNode Segment(JsonObject p)
    {
        var text = Str(p, "text");
        var engine = Engine(p["profile"] as JsonObject);
        var r = engine.Translate(text, Rules(p, engine.Profile.Table));
        var segs = new JsonArray();
        foreach (var s in r.Segments.Where(s => s.Kind != SegmentKind.Newline))
            segs.Add(SegmentJson(s, r));
        return new JsonObject { ["segments"] = segs, ["joined"] = CorpusRunner.Joined(r.Segments) };
    }

    private JsonNode Translate(JsonObject p)
    {
        var text = Str(p, "text");
        var engine = Engine(p["profile"] as JsonObject);
        IReadOnlyList<ParagraphStyle>? styles = p["styles"] is JsonArray sa
            ? sa.Select(x => Enum.Parse<ParagraphStyle>(x!.GetValue<string>(), true)).ToList() : null;
        // Word tables: {start, length, header, rows: [[[start, length], …], …]}; footnotes: {at, text}
        var tables = (p["tables"] as JsonArray)?.OfType<JsonObject>().Select(t => new TableRegion(
            t["start"]!.GetValue<int>(), t["length"]!.GetValue<int>(),
            (t["rows"] as JsonArray ?? new JsonArray()).OfType<JsonArray>().Select(row => (IReadOnlyList<TableCellSpan>)row.OfType<JsonArray>()
                .Select(c => new TableCellSpan(c[0]!.GetValue<int>(), c[1]!.GetValue<int>())).ToList()).ToList(),
            t["header"]?.GetValue<bool>() ?? true)).ToList();
        var notes = (p["notes"] as JsonArray)?.OfType<JsonObject>()
            .Select(n => (n["at"]!.GetValue<int>(), n["text"]?.GetValue<string>() ?? "")).ToList();
        // Word pictures: {at, path?, options?, caption?} — a tactile graphic, or only its description when path is null
        var graphics = (p["graphics"] as JsonArray)?.OfType<JsonObject>()
            .Select(g => new GraphicRegion(g["at"]!.GetValue<int>(), g["path"]?.GetValue<string>(), g["options"]?.GetValue<string>(), g["caption"]?.GetValue<string>())).ToList();
        var r = engine.Translate(text, Rules(p, engine.Profile.Table), styles, tables, notes, graphics);
        if (Bool(p, "recordUses", true)) _userRules?.RecordUses(r.AppliedRuleIds.Where(id => id > 0));

        var checks = Proofing.Check(r, engine.Profile);
        var pages = new JsonArray();
        var rendered = r.Document.Render(engine.Profile.ReviewMarks).ToList();
        int li = 0;
        foreach (var page in r.Document.Pages)
        {
            var lines = new JsonArray();
            foreach (var line in page.Lines)
            {
                var spans = new JsonArray();
                foreach (var s in line.Spans)
                {
                    int a = r.OriginalIndex(s.SourceStart);
                    int b = s.SourceLength > 0 ? r.OriginalIndex(s.SourceStart + s.SourceLength - 1) + 1 : a;
                    spans.Add(new JsonObject
                    {
                        ["cell"] = s.CellStart, ["cells"] = s.CellLength, ["start"] = a, ["length"] = Math.Max(0, b - a),
                        ["flags"] = Flags(s.Flags), ["ruleId"] = s.RuleId,
                    });
                }
                lines.Add(new JsonObject { ["cells"] = rendered[li++], ["spans"] = spans, ["pageNumber"] = line.IsPageNumber ? true : null,
                    ["printPageChange"] = line.IsPrintPage ? true : null, ["graphic"] = line.IsGraphic ? true : null, ["printPage"] = line.PrintPage,
                    ["header"] = line.IsHeader ? true : null, ["paragraph"] = line.Paragraph });
            }
            pages.Add(new JsonObject
            {
                ["number"] = page.Number, ["lines"] = lines, ["label"] = page.Label, ["volume"] = page.Volume,
                ["prelim"] = page.Prelim ? true : null,
            });
        }

        var outputs = p["outputs"] as JsonArray;
        bool Want(string f) => outputs?.Any(o => o?.GetValue<string>() == f) ?? false;
        return new JsonObject
        {
            ["pages"] = pages,
            // Words to check, then the layout guesses (joined lines, headings, lists) in text order
            ["review"] = new JsonArray(r.ReviewItems.Select(s => (JsonNode)SegmentJson(s, r))
                .Concat(r.FormatReview.Select(f => (JsonNode)new JsonObject
                {
                    ["start"] = f.Start, ["length"] = f.Length, ["text"] = f.Text, ["kind"] = "format",
                    ["flags"] = new JsonArray((JsonNode)f.Flag),
                }))
                // the check before printing (words cut mid-word, untranslatable characters, print pages, pictures, volumes)
                .Concat(checks.Select(c => (JsonNode)new JsonObject
                {
                    ["start"] = Math.Max(0, c.Start), ["length"] = c.Length, ["text"] = c.Message, ["kind"] = "check",
                    ["flags"] = new JsonArray((JsonNode)("Check" + c.Kind)), ["page"] = c.Page,
                }))
                .OrderBy(n => n!["start"]!.GetValue<int>()).ToArray()),
            ["appliedRuleIds"] = new JsonArray(r.AppliedRuleIds.Select(x => (JsonNode)x).ToArray()),
            ["volumes"] = new JsonArray(r.Document.Volumes.Select(v => (JsonNode)new JsonObject
            {
                ["number"] = v.Number, ["firstPage"] = v.FirstPage, ["pages"] = v.PageCount,
                ["firstBraille"] = v.FirstBraille, ["lastBraille"] = v.LastBraille, ["firstPrint"] = v.FirstPrint, ["lastPrint"] = v.LastPrint,
                ["brf"] = Want("brf") && r.Document.Volumes.Count > 1 ? BrailleWriters.ToBrf(r.Document, v.FirstPage, v.PageCount) : null,
            }).ToArray()),
            ["stats"] = new JsonObject
            {
                ["pages"] = r.Document.Pages.Count, ["lines"] = r.Document.AllLines.Count(),
                ["longWordSplits"] = r.Document.LongWordSplits, ["hardSplits"] = r.Document.HardSplits, ["checks"] = checks.Count,
                ["normalized"] = new JsonArray(r.Normalized.Changes.Select(c => (JsonNode)c).ToArray()),
                ["format"] = new JsonObject
                {
                    ["spacesCollapsed"] = r.FormatStats.SpacesCollapsed, ["linesJoined"] = r.FormatStats.LinesJoined,
                    ["blankLinesRemoved"] = r.FormatStats.BlankLinesRemoved, ["headings"] = r.FormatStats.Headings,
                    ["listItems"] = r.FormatStats.ListItems, ["blocks"] = r.FormatStats.Blocks, ["overrides"] = r.FormatStats.Overrides,
                },
            },
            ["unicode"] = Want("unicode") ? BrailleWriters.ToUnicodeText(r.Document, engine.Profile.ReviewMarks) : null,
            ["brf"] = Want("brf") ? BrailleWriters.ToBrf(r.Document) : null,
            ["pef"] = Want("pef") ? BrailleWriters.ToPef(r.Document, p["title"]?.GetValue<string>() ?? "document", source: SourceMap.Build(r, engine.Profile.Table)) : null,
            // the print text of each line, saved beside a BRF as file.brf.tbs (exact reading back)
            ["tbs"] = Want("brf") || Want("tbs") ? SourceMap.Build(r, engine.Profile.Table) : null,
        };
    }

    private JsonObject SegmentJson(Segment s, TranslationResult r)
    {
        int a = r.OriginalIndex(s.Start);
        int b = s.Length > 0 ? r.OriginalIndex(s.End - 1) + 1 : a;
        return new JsonObject
        {
            ["start"] = a, ["length"] = Math.Max(0, b - a), ["text"] = s.Text, ["kind"] = s.Kind.ToString(),
            ["flags"] = Flags(s.Flags), ["ruleId"] = s.RuleId, ["replacement"] = s.Replacement,
        };
    }

    private static JsonArray Flags(ReviewFlag f) => new(Enum.GetValues<ReviewFlag>()
        .Where(x => x != ReviewFlag.None && f.HasFlag(x)).Select(x => (JsonNode)x.ToString()).ToArray());

    private JsonNode RulesAdd(JsonObject p)
    {
        var store = Store();
        var word = Str(p, "word");
        CorrectionRule rule;
        if (p["text"] is JsonNode t)
            rule = new CorrectionRule { Kind = RuleKind.Text, Source = word, Result = t.GetValue<string>(), Table = p["table"]?.GetValue<string>() ?? "*" };
        else
        {
            var cells = p["cells"]?.GetValue<string>() ?? (p["dots"] is JsonNode d ? BrailleCells.FromDots(d.GetValue<string>()) : throw new ArgumentException("Give dots, cells or text"));
            rule = new CorrectionRule { Kind = RuleKind.Braille, Source = word, Result = BrailleCells.Parse(cells),
                Table = p["table"]?.GetValue<string>() ?? "th-g1.utb", TableVersion = Louis.Version };
        }
        var scope = Enum.Parse<RuleScope>(p["scope"]?.GetValue<string>() ?? "User", true);
        if (scope is RuleScope.Document or RuleScope.Once)
            throw new ArgumentException("Document/once rules are stored by the client with the document; send them in 'docRules'.");
        var added = store.Add(rule with
        {
            Scope = scope,
            Status = RuleStatus.Active,   // organisation corrections apply immediately (can be disabled later)
            CreatedBy = p["by"]?.GetValue<string>() ?? Environment.UserName,
            Note = p["note"]?.GetValue<string>(),
        });
        return RuleJson(added);
    }

    private JsonNode RulesList(JsonObject p) =>
        new JsonArray(Store().All(Bool(p, "includeDisabled", false)).Select(r => (JsonNode)RuleJson(r)).ToArray());

    private JsonNode RulesSetStatus(JsonObject p, RuleStatus status)
    {
        var id = p["id"]?.GetValue<long>() ?? throw new ArgumentException("id is required");
        Store().SetStatus(id, status, p["by"]?.GetValue<string>() ?? Environment.UserName, status == RuleStatus.Active ? "approved" : null);
        return RuleJson(Store().Get(id) ?? throw new ArgumentException($"rule {id} not found"));
    }

    private JsonNode RulesCheck(JsonObject p)
    {
        var table = p["table"]?.GetValue<string>() ?? "th-g1.utb";
        var engine = new BrailleEngine(new BrailleProfile { Table = table }, _segmenter);
        var arr = new JsonArray();
        foreach (var r in Store().All().Where(r => r.Kind == RuleKind.Braille && r.AppliesTo(table)))
        {
            var now = engine.TranslateWordRaw(r.Source);
            arr.Add(new JsonObject { ["id"] = r.Id, ["word"] = r.Source, ["rule"] = r.Result, ["table"] = now, ["redundant"] = now == r.Result });
        }
        return arr;
    }

    private static JsonNode Chord(JsonObject p)
    {
        var c = BrailleCells.FromChord(Str(p, "keys"));
        return new JsonObject { ["cell"] = c.ToString(), ["dots"] = BrailleCells.ToDots(c.ToString()), ["spoken"] = BrailleCells.Speak(c, p["lang"]?.GetValue<string>() != "en") };
    }

    private JsonNode Shutdown() { _stop.Cancel(); return true; }

    // ---------------- team corrections (shared folder) and backup ----------------

    private static TeamRules Team(JsonObject p) => new(Str(p, "folder"));

    /// <summary>A rule from {kind, source, result, table} (either case: as sent, or as rules.list / team.proposals give it).</summary>
    private static CorrectionRule RuleFrom(JsonObject o)
    {
        string? Get(string k) => (o[k] ?? o[char.ToUpperInvariant(k[0]) + k[1..]])?.GetValue<string>();
        return new CorrectionRule
        {
            Kind = Enum.Parse<RuleKind>(Get("kind") ?? "Braille", true),
            Source = Get("source") ?? throw new ArgumentException("source?"), Result = Get("result") ?? "", Table = Get("table") ?? "*",
            Note = Get("note"), CreatedBy = Get("createdBy"),
        };
    }

    private static JsonNode TeamStatus(JsonObject p)
    {
        var t = Team(p);
        bool reachable = Directory.Exists(t.Folder);
        return new JsonObject
        {
            ["reachable"] = reachable, ["approved"] = reachable ? t.Approved().Count : 0,
            ["proposals"] = reachable ? t.Proposals().Count : 0, ["path"] = t.RulesPath,
        };
    }

    /// <summary>team.propose {folder, who, ids?}: sends one's own corrections (all active ones, or the ids) for approval.</summary>
    private JsonNode TeamPropose(JsonObject p)
    {
        var ids = (p["ids"] as JsonArray)?.Select(x => x!.GetValue<long>()).ToHashSet();
        var mine = Store().All().Where(r => r.Kind != RuleKind.Back && r.Scope is RuleScope.User or RuleScope.Organization && (ids is null || ids.Contains(r.Id)));
        var who = p["who"]?.GetValue<string>() ?? Environment.UserName;
        return new JsonObject { ["sent"] = Team(p).Propose(mine, who) };
    }

    private static JsonNode TeamProposals(JsonObject p)
    {
        var arr = new JsonArray();
        foreach (var x in Team(p).Proposals())
        {
            var o = RuleJson(x.Rule);
            o["file"] = x.File; o["who"] = x.Who; o["teamResult"] = x.TeamResult;
            arr.Add(o);
        }
        return arr;
    }

    /// <summary>team.decide {folder, approve, by, items: [{file, kind, source, table, result}]}.</summary>
    private static JsonNode TeamDecide(JsonObject p)
    {
        var items = (p["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(o => (Str(o, "file"), RuleFrom(o))).ToList();
        int n = Team(p).Decide(items, Bool(p, "approve", true), p["by"]?.GetValue<string>() ?? Environment.UserName);
        return new JsonObject { ["count"] = n };
    }

    /// <summary>rules.export {path}: one's corrections as JSON (backup, moving to another computer).</summary>
    private JsonNode RulesExport(JsonObject p)
    {
        var path = Str(p, "path");
        Store().ExportJson(path);
        return new JsonObject { ["count"] = Store().All().Count };
    }

    /// <summary>rules.import {path}: adds the corrections of a JSON file that are not here yet.</summary>
    private JsonNode RulesImport(JsonObject p)
    {
        var rules = RuleSet.LoadJson(Str(p, "path"));
        var have = Store().All(true);
        int added = 0;
        foreach (var r in rules)
        {
            if (have.Any(h => h.Kind == r.Kind && h.Source == r.Source && h.Table == r.Table && h.Result == r.Result)) continue;
            Store().Add(r with { Id = 0 });
            added++;
        }
        return new JsonObject { ["added"] = added, ["total"] = rules.Count };
    }

    private static JsonObject RuleJson(CorrectionRule r) =>
        JsonNode.Parse(JsonSerializer.Serialize(r, CorrectionStore.Json))!.AsObject();

    // ---------------- helpers ----------------

    private CorrectionStore Store() => _userRules ?? throw new RpcException(-32001, "No user rules store configured");

    private BrailleEngine Engine(JsonObject? pr)
    {
        var p = new BrailleProfile();
        if (pr is not null)
        {
            p = p with
            {
                Table = TableOf(pr) ?? p.Table,
                ThaiTable = pr["thaiTable"]?.GetValue<string>() ?? p.ThaiTable,
                LanguageTables = (pr["languageTables"] as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>())
                    ?? (IReadOnlyDictionary<string, string>)p.LanguageTables,
                CellsPerLine = pr["width"]?.GetValue<int>() ?? p.CellsPerLine,
                LinesPerPage = pr["lines"]?.GetValue<int>() ?? p.LinesPerPage,
                ParagraphIndent = pr["indent"]?.GetValue<int>() ?? p.ParagraphIndent,
                SpaceBetweenThaiWords = pr["spaceWords"]?.GetValue<bool>() ?? false,
                ReviewMarks = pr["reviewMarks"]?.GetValue<bool>() ?? false,
                MarkdownHeadings = pr["markdown"]?.GetValue<bool>() ?? false,
                PageNumbers = Enum.Parse<PageNumberPosition>(pr["pageNumbers"]?.GetValue<string>() ?? "None", true),
                PrintPages = Enum.Parse<PrintPagePosition>(pr["printPages"]?.GetValue<string>() ?? "TopCorner", true),
                MarginTop = pr["marginTop"]?.GetValue<int>() ?? 0,
                MarginBottom = pr["marginBottom"]?.GetValue<int>() ?? 0,
                MarginLeft = pr["marginLeft"]?.GetValue<int>() ?? 0,
                MarginRight = pr["marginRight"]?.GetValue<int>() ?? 0,
                MarginsAtPrint = pr["marginsAtPrint"]?.GetValue<bool>() ?? false,
                Format = Enum.Parse<FormatMode>(pr["format"]?.GetValue<string>() ?? "Auto", true),
                FormatRules = ParseRules(pr["formatRules"] as JsonObject),
                FormatOverrides = (pr["formatOverrides"] as JsonArray)?.OfType<JsonObject>()
                    .Select(o => new FormatOverride(o["key"]?.GetValue<string>() ?? "", o["kind"]?.GetValue<string>() ?? "body"))
                    .Where(o => o.Key.Length > 0).ToList() ?? (IReadOnlyList<FormatOverride>)Array.Empty<FormatOverride>(),
                RunningHead = pr["runningHead"]?.GetValue<string>(),
                RunningHeadFirstPage = pr["runningHeadFirstPage"]?.GetValue<bool>() ?? false,
                Book = pr["book"] is JsonObject bk ? ParseBook(bk) : p.Book,
                Tables = pr["tables"]?.GetValue<string>() is string ts ? Enum.Parse<TableStyle>(ts, true) : p.Tables,
                Notes = pr["notes"]?.GetValue<string>() is string ns ? Enum.Parse<NotePlacement>(ns, true) : p.Notes,
            };
            if (pr["paper"]?.GetValue<string>() is string paper)
            {
                if (!BrailleProfile.Papers.TryGetValue(paper, out var pt)) throw new ArgumentException($"Unknown paper '{paper}'");
                // Width/lines given = characters/lines of text; the margins are added around them.
                p = p with
                {
                    MarginTop = pr["marginTop"]?.GetValue<int>() ?? pt.Top, MarginBottom = pr["marginBottom"]?.GetValue<int>() ?? pt.Bottom,
                    MarginLeft = pr["marginLeft"]?.GetValue<int>() ?? pt.Left, MarginRight = pr["marginRight"]?.GetValue<int>() ?? pt.Right,
                };
                p = p with
                {
                    CellsPerLine = pr["width"] is null ? pt.Cells : p.CellsPerLine + p.MarginLeft + p.MarginRight,
                    LinesPerPage = pr["lines"] is null ? pt.Lines : p.LinesPerPage + p.MarginTop + p.MarginBottom,
                };
            }
            else p = p with
            {
                CellsPerLine = p.CellsPerLine + p.MarginLeft + p.MarginRight,
                LinesPerPage = p.LinesPerPage + p.MarginTop + p.MarginBottom,
            };
        }
        if (p.CellsPerLine < 4 || p.CellsPerLine > 200 || p.LinesPerPage < 1 || p.LinesPerPage > 200)
            throw new ArgumentException("width must be 4–200 cells and lines 1–200");
        if (!KnownTable(p.Table)) throw new ArgumentException($"Unknown table '{p.Table}' (see the tables method)");
        if (!ThaiBraille.Core.Translation.TableCatalog.IsThai(p.ThaiTable)) throw new ArgumentException($"thaiTable must be a Thai table, not '{p.ThaiTable}'");
        foreach (var (script, file) in p.LanguageTables)
            if (ThaiBraille.Core.Translation.TableCatalog.Find(file)?.Script != script)
                throw new ArgumentException($"languageTables: '{file}' is not a table for {script}");
        return new BrailleEngine(p, _segmenter);
    }

    private RuleSet? Rules(JsonObject p, string table)
    {
        var levels = new List<IEnumerable<CorrectionRule>>();
        // the team's approved corrections first (organisation level): a person's own corrections win over them
        var team = p["teamFolder"]?.GetValue<string>() ?? (p["profile"] as JsonObject)?["teamFolder"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(team)) levels.Add(new TeamRules(team).Approved());
        if (Bool(p, "useUserRules", true) && _userRules is not null) levels.Add(_userRules.All());
        if (p["docRules"] is JsonArray doc)
            levels.Add(JsonSerializer.Deserialize<List<CorrectionRule>>(doc.ToJsonString(), CorrectionStore.Json)!
                .Select(r => r with { Scope = r.Scope == RuleScope.Once ? RuleScope.Once : RuleScope.Document }));
        return levels.Count == 0 ? null : RuleSet.Build(table, levels.ToArray());
    }

    private static string Str(JsonObject p, string k) => p[k]?.GetValue<string>() ?? throw new ArgumentException($"'{k}' is required");
    private static bool Bool(JsonObject p, string k, bool d) => p[k]?.GetValue<bool>() ?? d;

    public void Dispose() { _userRules?.Dispose(); _stop.Dispose(); }
}

public sealed class RpcException : Exception
{
    public int Code { get; }
    public RpcException(int code, string message) : base(message) => Code = code;
}
