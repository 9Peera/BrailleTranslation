// BrailleCore client for the Word add-in (VSTO, .NET Framework 4.8) and any other .NET host.
// Single file, C# 7.3, no dependencies: talks JSON-RPC 2.0 (one message per line) over the per-user
// named pipe opened by "tbs serve". Starts the service on demand when a path to tbs.exe is given.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;

namespace ThaiBraille.Client
{
    public sealed class BrailleCoreException : Exception
    {
        public int Code { get; private set; }
        public BrailleCoreException(int code, string message) : base(message) { Code = code; }
    }

    /// <summary>Layout options sent with each request (all optional; service defaults apply).</summary>
    public sealed class BrailleProfileOptions
    {
        public string Table = "th-g1.utb";
        public int? Width;
        public int? Lines;
        public string Paper;          // a4, braille-11x11.5, letter, ...
        public int? Indent;
        public bool SpaceWords;
        public bool ReviewMarks;
        public bool Markdown;
        public string PageNumbers = "None"; // None, BottomRight, TopRight, TopLeft
        public string PrintPages = "TopCorner";  // print page references: None, Line, TopCorner, Both
        public int MarginTop, MarginBottom, MarginLeft, MarginRight;   // lines / cells
        public string Format = "Auto";      // Auto (automatic formatting), Original (as typed), Custom (FormatRules)
        /// <summary>Custom rules: collapseSpaces, tidyPunctuation, joinLines, detectHeadings, detectLists, flushLeftShortLines.</summary>
        public Dictionary<string, bool> FormatRules;
        /// <summary>Corrections of the automatic layout: key (first words of a paragraph) → kind (body, block, heading1-3, list, break, join).</summary>
        public List<KeyValuePair<string, string>> FormatOverrides;
        public string RunningHead;          // หัวกระดาษ (null = none)
        public bool RunningHeadFirstPage;
        /// <summary>Book production (cover, contents, volumes): the service's "book" object, or null.</summary>
        public Dictionary<string, object> Book;
        /// <summary>Tables: Auto (columns when they fit), Columns or Listed. Notes: Paragraph, Chapter, End or Inline.</summary>
        public string Tables = "Auto", Notes = "Paragraph";
        /// <summary>Thai table for Thai words when <see cref="Table"/> is another language (null = th-g1.utb).</summary>
        public string ThaiTable;
        /// <summary>Script (lao, khmer, myanmar, han, kana, hangul) → table for text in that script.</summary>
        public Dictionary<string, string> LanguageTables;
        public string TeamFolder;           // shared folder of approved team corrections
        public bool MarginsAtPrint;         // as you see: pages without margins (added when embossing)

        /// <summary>The profile as the service's JSON object (for methods that take a "profile").</summary>
        public Dictionary<string, object> ToJsonPublic() { return ToJson(); }

        internal Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object>
            {
                { "table", Table }, { "spaceWords", SpaceWords }, { "reviewMarks", ReviewMarks },
                { "markdown", Markdown }, { "pageNumbers", PageNumbers }, { "printPages", PrintPages ?? "TopCorner" },
                { "marginTop", MarginTop }, { "marginBottom", MarginBottom }, { "marginLeft", MarginLeft }, { "marginRight", MarginRight },
            };
            if (Width.HasValue) d["width"] = Width.Value;
            if (Lines.HasValue) d["lines"] = Lines.Value;
            if (Indent.HasValue) d["indent"] = Indent.Value;
            if (Paper != null) d["paper"] = Paper;
            d["format"] = Format ?? "Auto";
            if (FormatRules != null) d["formatRules"] = FormatRules.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            if (FormatOverrides != null && FormatOverrides.Count > 0)
                d["formatOverrides"] = FormatOverrides.Select(kv => (object)new Dictionary<string, object> { { "key", kv.Key }, { "kind", kv.Value } }).ToList();
            if (!string.IsNullOrWhiteSpace(RunningHead)) d["runningHead"] = RunningHead.Trim();
            if (RunningHeadFirstPage) d["runningHeadFirstPage"] = true;
            if (!string.IsNullOrEmpty(ThaiTable)) d["thaiTable"] = ThaiTable;
            if (Book != null) d["book"] = Book;
            if (!string.IsNullOrWhiteSpace(TeamFolder)) d["teamFolder"] = TeamFolder;
            if (MarginsAtPrint) d["marginsAtPrint"] = true;
            if (!string.IsNullOrEmpty(Tables) && Tables != "Auto") d["tables"] = Tables;
            if (!string.IsNullOrEmpty(Notes) && Notes != "Paragraph") d["notes"] = Notes;
            if (LanguageTables != null && LanguageTables.Count > 0)
                d["languageTables"] = LanguageTables.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            return d;
        }
    }

    public sealed class GraphicDot { public double X, Y; public bool Braille; }

    /// <summary>A word that reads both as Thai and as English: the reading chosen and the other one.</summary>
    public sealed class BackReview { public string Cells, Text, Alternative; public bool English; }

    public sealed class BackResult
    {
        public string Text;
        public List<BackReview> Reviews = new List<BackReview>();
        public int FromSource, Lines;
    }

    /// <summary>A tactile graphic: braille-cell lines (graphic.cells) or raised dots in mm (graphic.page).</summary>
    public sealed class GraphicResult
    {
        public List<string> Lines = new List<string>();
        public List<GraphicDot> Dots = new List<GraphicDot>();
        public string Description;
        public int Threshold;
        public double WidthMm, HeightMm;
    }

    public sealed class CellSpan
    {
        public int Cell, Cells, Start, Length;
        public string[] Flags;
        public long? RuleId;
        public bool NeedsReview { get { return Flags != null && Flags.Length > 0; } }
    }

    public sealed class BrailleLine
    {
        public string Cells;
        public List<CellSpan> Spans = new List<CellSpan>();
        public bool IsPageNumber;
        public bool IsPrintPageChange;   // line of dots 3-6 with a print page number
        public bool IsHeader;            // running head line
        public int Paragraph = -1;       // paragraph of the laid-out text (-1 for layout lines)
        public string PrintPage;         // print page this line is on (null before the first marker)

        /// <summary>Source offset (in the text that was sent) for a routing-key press, or -1.</summary>
        public int SourceAt(int cell)
        {
            foreach (var s in Spans) if (cell >= s.Cell && cell < s.Cell + Math.Max(1, s.Cells)) return s.Start;
            return -1;
        }
    }

    public sealed class BraillePage
    {
        public int Number;
        /// <summary>The number as shown ("12", "ก2"; "" on a cover), the volume, and whether it is a preliminary page.</summary>
        public string Label;
        public int Volume = 1;
        public bool Prelim;
        public List<BrailleLine> Lines = new List<BrailleLine>();
    }

    public sealed class ReviewItem
    {
        public int Start, Length;
        public string Text, Kind;
        public string[] Flags;
    }

    /// <summary>OCR for images and scanned PDF pages. Engine: none, auto, typhoon, tesseract.</summary>
    public sealed class OcrOptions
    {
        public string Engine = "none";
        public string Url, Model, ApiKey, Tesseract, Langs;
        public bool Force;

        internal Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object> { { "engine", Engine ?? "none" }, { "force", Force } };
            if (!string.IsNullOrEmpty(Url)) d["url"] = Url;
            if (!string.IsNullOrEmpty(Model)) d["model"] = Model;
            if (!string.IsNullOrEmpty(ApiKey)) d["apiKey"] = ApiKey;
            if (!string.IsNullOrEmpty(Tesseract)) d["tesseract"] = Tesseract;
            if (!string.IsNullOrEmpty(Langs)) d["langs"] = Langs;
            return d;
        }
    }

    /// <summary>An imported document: Text is translator input with Markdown headings (translate with Markdown = true).</summary>
    public sealed class ImportResult
    {
        public string Title, Format, Text;
        public int PageCount;
        public List<string> Warnings = new List<string>();
        public List<int> OcrPages = new List<int>(), UnreadPages = new List<int>();
    }

    public sealed class TranslateResult
    {
        public List<BraillePage> Pages = new List<BraillePage>();
        public List<ReviewItem> Review = new List<ReviewItem>();
        public List<long> AppliedRuleIds = new List<long>();
        public int PageCount, LineCount, LongWordSplits, HardSplits;
        /// <summary>What the automatic formatting did (spacesCollapsed, linesJoined, blankLinesRemoved, headings, listItems, blocks, overrides).</summary>
        public Dictionary<string, int> FormatStats = new Dictionary<string, int>();
        public string Unicode, Brf, Pef;
        /// <summary>The print text of each line, saved beside a BRF as file.brf.tbs (exact reading back).</summary>
        public string Source;
        /// <summary>Volumes of a book (one for an ordinary document); each with its own BRF when there are several.</summary>
        public List<VolumeInfo> Volumes = new List<VolumeInfo>();
        /// <summary>Things to look at before printing (review items of kind "check").</summary>
        public List<ReviewItem> Checks { get { return Review.Where(r => r.Kind == "check").ToList(); } }
    }

    public sealed class VolumeInfo
    {
        public int Number, FirstPage, Pages, FirstBraille, LastBraille;
        public string FirstPrint, LastPrint, Brf;
    }

    public sealed class BrailleCoreClient : IDisposable
    {
        private readonly string _pipeName;
        private readonly string _serverExe;
        private readonly int _timeoutMs;
        private NamedPipeClientStream _pipe;
        private StreamReader _reader;
        private StreamWriter _writer;
        private long _nextId;
        private readonly object _gate = new object();

        /// <param name="pipeName">Defaults to the per-user name used by "tbs serve".</param>
        /// <param name="serverExe">Path to tbs.exe; when set, the service is started if it is not running.</param>
        public BrailleCoreClient(string pipeName = null, string serverExe = null, int connectTimeoutMs = 4000)
        {
            _pipeName = pipeName ?? DefaultPipeName;
            _serverExe = serverExe;
            _timeoutMs = connectTimeoutMs;
        }

        public static string DefaultPipeName { get { return "ThaiBrailleStudio.Core." + Environment.UserName; } }

        public bool IsConnected { get { return _pipe != null && _pipe.IsConnected; } }

        public void Connect()
        {
            if (IsConnected) return;
            if (TryConnect(_serverExe == null ? _timeoutMs : 300)) return;
            if (_serverExe == null) throw new BrailleCoreException(-1, "BrailleCore service is not running (pipe " + _pipeName + ").");
            var psi = new ProcessStartInfo(_serverExe, "serve --pipe \"" + _pipeName + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process.Start(psi);
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(_timeoutMs, 8000));
            while (DateTime.UtcNow < deadline) { if (TryConnect(500)) return; }
            throw new BrailleCoreException(-1, "Started " + _serverExe + " but could not connect to pipe " + _pipeName + ".");
        }

        private bool TryConnect(int ms)
        {
            try
            {
                var p = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.None);
                p.Connect(ms);
                _pipe = p;
                var utf8 = new UTF8Encoding(false);
                _reader = new StreamReader(p, utf8, false, 65536);
                _writer = new StreamWriter(p, utf8, 65536) { AutoFlush = true, NewLine = "\n" };
                return true;
            }
            catch (TimeoutException) { return false; }
            catch (IOException) { return false; }
        }

        /// <summary>Raw JSON-RPC call. Returns the "result" value (Dictionary / List / string / double / long / bool / null).</summary>
        public object Call(string method, Dictionary<string, object> parameters = null)
        {
            lock (_gate)
            {
                Connect();
                long id = ++_nextId;
                var req = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "method", method } };
                if (parameters != null) req["params"] = parameters;
                _writer.WriteLine(MiniJson.Write(req));
                var line = _reader.ReadLine();
                if (line == null) { Dispose(); throw new BrailleCoreException(-1, "BrailleCore service closed the connection."); }
                var resp = MiniJson.Parse(line) as Dictionary<string, object>;
                if (resp == null) throw new BrailleCoreException(-32700, "Invalid response");
                object err;
                if (resp.TryGetValue("error", out err) && err is Dictionary<string, object>)
                {
                    var e = (Dictionary<string, object>)err;
                    throw new BrailleCoreException(Convert.ToInt32(e["code"], CultureInfo.InvariantCulture), Convert.ToString(e["message"], CultureInfo.InvariantCulture));
                }
                object result;
                resp.TryGetValue("result", out result);
                return result;
            }
        }

        public Dictionary<string, object> Info() { return (Dictionary<string, object>)Call("info"); }

        /// <param name="docRules">Document-level corrections stored with the document (CorrectionRule JSON objects).</param>
        /// <param name="outputs">Any of "unicode", "brf", "pef".</param>
        public TranslateResult Translate(string text, BrailleProfileOptions profile = null,
            IEnumerable<Dictionary<string, object>> docRules = null, IEnumerable<string> outputs = null, string title = null,
            IEnumerable<string> styles = null, IEnumerable<Dictionary<string, object>> tables = null,
            IEnumerable<Dictionary<string, object>> notes = null, IEnumerable<Dictionary<string, object>> graphics = null)
        {
            var p = new Dictionary<string, object> { { "text", text }, { "profile", (profile ?? new BrailleProfileOptions()).ToJson() } };
            if (docRules != null) p["docRules"] = docRules.Cast<object>().ToList();
            if (outputs != null) p["outputs"] = outputs.Cast<object>().ToList();
            if (title != null) p["title"] = title;
            // one paragraph style per line (Word heading / list / quote styles); null = the translator guesses
            if (styles != null) p["styles"] = styles.Cast<object>().ToList();
            // Word tables {start, length, header, rows: [[[start, length]…]…]} and footnotes {at, text}
            if (tables != null) p["tables"] = tables.Cast<object>().ToList();
            if (notes != null) p["notes"] = notes.Cast<object>().ToList();
            // Word pictures {at, path?, options?, caption?}: a tactile graphic, or its description when there is no path
            if (graphics != null) p["graphics"] = graphics.Cast<object>().ToList();
            var r = (Dictionary<string, object>)Call("translate", p);
            var res = new TranslateResult();
            foreach (Dictionary<string, object> pg in (List<object>)r["pages"])
            {
                var page = new BraillePage
                {
                    Number = Int(pg["number"]),
                    Label = pg.ContainsKey("label") ? pg["label"] as string : null,
                    Volume = pg.ContainsKey("volume") && pg["volume"] != null ? Int(pg["volume"]) : 1,
                    Prelim = pg.ContainsKey("prelim") && pg["prelim"] is bool pb && pb,
                };
                foreach (Dictionary<string, object> ln in (List<object>)pg["lines"])
                {
                    var line = new BrailleLine { Cells = (string)ln["cells"], IsPageNumber = ln.ContainsKey("pageNumber") && ln["pageNumber"] is bool && (bool)ln["pageNumber"],
                        IsPrintPageChange = ln.ContainsKey("printPageChange") && ln["printPageChange"] is bool && (bool)ln["printPageChange"],
                        PrintPage = ln.ContainsKey("printPage") ? ln["printPage"] as string : null,
                        IsHeader = ln.ContainsKey("header") && ln["header"] is bool && (bool)ln["header"],
                        Paragraph = ln.ContainsKey("paragraph") && ln["paragraph"] != null ? Int(ln["paragraph"]) : -1 };
                    foreach (Dictionary<string, object> sp in (List<object>)ln["spans"])
                        line.Spans.Add(new CellSpan
                        {
                            Cell = Int(sp["cell"]), Cells = Int(sp["cells"]), Start = Int(sp["start"]), Length = Int(sp["length"]),
                            Flags = Strings(sp["flags"]), RuleId = sp["ruleId"] == null ? (long?)null : Convert.ToInt64(sp["ruleId"], CultureInfo.InvariantCulture),
                        });
                    page.Lines.Add(line);
                }
                res.Pages.Add(page);
            }
            foreach (Dictionary<string, object> rv in (List<object>)r["review"])
                res.Review.Add(new ReviewItem { Start = Int(rv["start"]), Length = Int(rv["length"]), Text = (string)rv["text"], Kind = (string)rv["kind"], Flags = Strings(rv["flags"]) });
            foreach (var id in (List<object>)r["appliedRuleIds"]) res.AppliedRuleIds.Add(Convert.ToInt64(id, CultureInfo.InvariantCulture));
            var st = (Dictionary<string, object>)r["stats"];
            res.PageCount = Int(st["pages"]); res.LineCount = Int(st["lines"]);
            res.LongWordSplits = Int(st["longWordSplits"]); res.HardSplits = Int(st["hardSplits"]);
            object fs;
            if (st.TryGetValue("format", out fs) && fs is Dictionary<string, object>)
                foreach (var kv in (Dictionary<string, object>)fs) res.FormatStats[kv.Key] = Int(kv.Value);
            res.Unicode = r["unicode"] as string; res.Brf = r["brf"] as string; res.Pef = r["pef"] as string;
            res.Source = r.ContainsKey("tbs") ? r["tbs"] as string : null;
            if (r.ContainsKey("volumes") && r["volumes"] is List<object> vols)
                foreach (Dictionary<string, object> v in vols)
                    res.Volumes.Add(new VolumeInfo
                    {
                        Number = Int(v["number"]), FirstPage = Int(v["firstPage"]), Pages = Int(v["pages"]),
                        FirstBraille = Int(v["firstBraille"]), LastBraille = Int(v["lastBraille"]),
                        FirstPrint = v["firstPrint"] as string, LastPrint = v["lastPrint"] as string, Brf = v.ContainsKey("brf") ? v["brf"] as string : null,
                    });
            return res;
        }

        /// <summary>Saves a correction typed with six keys (dots like "1245-136") in the user's store.</summary>
        public Dictionary<string, object> AddBrailleCorrection(string word, string dots, string table, string scope = "User", string note = null)
        {
            var p = new Dictionary<string, object> { { "word", word }, { "dots", dots }, { "table", table }, { "scope", scope } };
            if (note != null) p["note"] = note;
            return (Dictionary<string, object>)Call("rules.add", p);
        }

        /// <summary>Saves a print correction; '|' marks word breaks (e.g. "ถูก|วาง").</summary>
        public Dictionary<string, object> AddTextCorrection(string word, string correctText, string scope = "User")
        {
            return (Dictionary<string, object>)Call("rules.add", new Dictionary<string, object> { { "word", word }, { "text", correctText }, { "scope", scope } });
        }

        /// <summary>Imports TXT, MD, HTML, EPUB, DAISY 2.02/3, DOCX, PDF or an image (OCR) into translator text.</summary>
        // ---------------- team corrections, backup of corrections, batch

        public Dictionary<string, object> TeamStatus(string folder)
        { return (Dictionary<string, object>)Call("team.status", new Dictionary<string, object> { { "folder", folder } }); }

        public List<Dictionary<string, object>> TeamList(string folder)
        { return ((List<object>)Call("team.list", new Dictionary<string, object> { { "folder", folder } })).Cast<Dictionary<string, object>>().ToList(); }

        /// <summary>Sends one's own corrections (all, or the ids) to the team for approval; returns how many were new.</summary>
        public int TeamPropose(string folder, string who, IEnumerable<long> ids = null)
        {
            var p = new Dictionary<string, object> { { "folder", folder }, { "who", who } };
            if (ids != null) p["ids"] = ids.Cast<object>().ToList();
            return Convert.ToInt32(((Dictionary<string, object>)Call("team.propose", p))["sent"]);
        }

        public List<Dictionary<string, object>> TeamProposals(string folder)
        { return ((List<object>)Call("team.proposals", new Dictionary<string, object> { { "folder", folder } })).Cast<Dictionary<string, object>>().ToList(); }

        /// <summary>Approves or rejects proposals (items as returned by TeamProposals).</summary>
        public int TeamDecide(string folder, IEnumerable<Dictionary<string, object>> items, bool approve, string by)
        {
            var p = new Dictionary<string, object> { { "folder", folder }, { "approve", approve }, { "by", by }, { "items", items.Cast<object>().ToList() } };
            return Convert.ToInt32(((Dictionary<string, object>)Call("team.decide", p))["count"]);
        }

        public bool TeamRemove(string folder, Dictionary<string, object> rule)
        {
            var p = new Dictionary<string, object>(rule) { ["folder"] = folder };
            return (bool)((Dictionary<string, object>)Call("team.remove", p))["removed"];
        }

        public int ExportRules(string path)
        { return Convert.ToInt32(((Dictionary<string, object>)Call("rules.export", new Dictionary<string, object> { { "path", path } }))["count"]); }

        public int ImportRules(string path)
        { return Convert.ToInt32(((Dictionary<string, object>)Call("rules.import", new Dictionary<string, object> { { "path", path } }))["added"]); }

        public ImportResult Import(string path, OcrOptions ocr = null)
        {
            var p = new Dictionary<string, object> { { "path", path } };
            if (ocr != null) p["ocr"] = ocr.ToJson();
            var r = (Dictionary<string, object>)Call("import", p);
            var res = new ImportResult
            {
                Title = r["title"] as string ?? "", Format = r["format"] as string ?? "", Text = r["text"] as string ?? "",
                PageCount = Convert.ToInt32(r["pageCount"]),
            };
            foreach (var w in (List<object>)r["warnings"]) res.Warnings.Add((string)w);
            foreach (var n in (List<object>)r["ocrPages"]) res.OcrPages.Add(Convert.ToInt32(n));
            foreach (var n in (List<object>)r["unreadPages"]) res.UnreadPages.Add(Convert.ToInt32(n));
            return res;
        }

        /// <summary>Brings OCR engines up to date (models, prompt, server model). ifDue: at most once a day.
        /// Returns lists "updated", "current", "notices", "errors" (or "skipped" = true).</summary>
        public Dictionary<string, object> UpdateOcr(OcrOptions ocr, bool ifDue)
        {
            var p = new Dictionary<string, object> { { "ifDue", ifDue } };
            if (ocr != null)
            {
                if (!string.IsNullOrEmpty(ocr.Url)) p["url"] = ocr.Url;
                if (!string.IsNullOrEmpty(ocr.ApiKey)) p["apiKey"] = ocr.ApiKey;
                if (!string.IsNullOrEmpty(ocr.Model)) p["model"] = ocr.Model;
                if (!string.IsNullOrEmpty(ocr.Tesseract)) p["tesseract"] = ocr.Tesseract;
            }
            return (Dictionary<string, object>)Call("ocr.update", p);
        }

        /// <summary>Braille → Thai print: a .brf/.pef/Unicode braille file, or cells when path is null.</summary>
        public string BackTranslate(string path, string cells, string table)
        {
            var p = new Dictionary<string, object> { { "table", table ?? "th-g1.utb" } };
            if (!string.IsNullOrEmpty(path)) p["path"] = path; else p["cells"] = cells ?? "";
            return (string)((Dictionary<string, object>)Call("backtranslate", p))["text"];
        }

        /// <summary>Reading back with the words that read both as Thai and as English, and the lines taken from the
        /// print text kept with the file.</summary>
        public BackResult BackTranslateDetailed(string path, string cells, string table)
        {
            var p = new Dictionary<string, object> { { "table", table ?? "th-g1.utb" } };
            if (!string.IsNullOrEmpty(path)) p["path"] = path; else p["cells"] = cells ?? "";
            var r = (Dictionary<string, object>)Call("backtranslate", p);
            var res = new BackResult
            {
                Text = (string)r["text"],
                FromSource = r.ContainsKey("fromSource") ? Int(r["fromSource"]) : 0,
                Lines = r.ContainsKey("lines") ? Int(r["lines"]) : 0,
            };
            if (r.ContainsKey("review") && r["review"] is List<object> rv)
                foreach (Dictionary<string, object> x in rv)
                    res.Reviews.Add(new BackReview
                    {
                        Cells = (string)x["cells"], Text = (string)x["text"], Alternative = (string)x["alternative"],
                        English = x["english"] is bool b && b,
                    });
            return res;
        }

        /// <summary>Remembers how a word in braille is read back (e.g. ⠛⠙ → "good").</summary>
        public void AddBackRule(string cells, string text, string table)
        {
            Call("rules.addBack", new Dictionary<string, object> { { "cells", cells }, { "text", text }, { "table", table ?? "th-g1.utb" } });
        }

        /// <summary>
        /// Builds a problem report (saved as a file too). Returns subject, body, file, mailto, gmail, github, to.
        /// braille null = translated from text with the profile.
        /// </summary>
        public Dictionary<string, string> BuildReport(string description, string contact, string app,
            Dictionary<string, string> settings, string text, string braille, BrailleProfileOptions profile)
        {
            var p = new Dictionary<string, object> { { "description", description ?? "" } };
            if (!string.IsNullOrEmpty(contact)) p["contact"] = contact;
            if (!string.IsNullOrEmpty(app)) p["app"] = app;
            if (settings != null) p["settings"] = settings.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            if (!string.IsNullOrEmpty(text)) p["text"] = text;
            if (!string.IsNullOrEmpty(braille)) p["braille"] = braille;
            if (profile != null) p["profile"] = profile.ToJson();
            var r = (Dictionary<string, object>)Call("report.build", p);
            return r.ToDictionary(kv => kv.Key, kv => kv.Value as string ?? "");
        }

        /// <summary>Adds a line to the shared error log (never throws).</summary>
        public void LogError(string source, string message)
        {
            try { Call("log.error", new Dictionary<string, object> { { "source", source }, { "message", message ?? "" } }); } catch { }
        }

        /// <summary>Checks the Typhoon connection. apiKey null = the saved key. Returns (ok, message).</summary>
        /// <summary>graphic.cells: a picture as braille cells (any embosser, BRF). Options: path, cells, lines, dots (6/8),
        /// mode (Auto/Lines/Areas), threshold, invert, thicken, minSpeck, preview (PNG path to write).</summary>
        public GraphicResult GraphicCells(Dictionary<string, object> options)
        {
            var r = (Dictionary<string, object>)Call("graphic.cells", options);
            return new GraphicResult
            {
                Lines = ((List<object>)r["lines"]).Cast<string>().ToList(),
                Description = (string)r["description"],
                Threshold = Int(r["threshold"]),
            };
        }

        /// <summary>graphic.page: a high-resolution page (dots in mm) for the embosser's Windows driver. Options: path or
        /// test=true, title, widthMm, heightMm, marginMm, pitchMm, mode, threshold, invert, thicken, minSpeck, preview.</summary>
        public GraphicResult GraphicPage(Dictionary<string, object> options)
        {
            var r = (Dictionary<string, object>)Call("graphic.page", options);
            var res = new GraphicResult
            {
                Description = (string)r["description"],
                WidthMm = Convert.ToDouble(r["widthMm"], CultureInfo.InvariantCulture),
                HeightMm = Convert.ToDouble(r["heightMm"], CultureInfo.InvariantCulture),
            };
            foreach (List<object> d in (List<object>)r["dots"])
                res.Dots.Add(new GraphicDot
                {
                    X = Convert.ToDouble(d[0], CultureInfo.InvariantCulture), Y = Convert.ToDouble(d[1], CultureInfo.InvariantCulture),
                    Braille = Convert.ToInt32(d[2], CultureInfo.InvariantCulture) == 1,
                });
            return res;
        }

        public KeyValuePair<bool, string> TestOcr(string url, string apiKey, string model)
        {
            var p = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(url)) p["url"] = url;
            if (!string.IsNullOrEmpty(apiKey)) p["apiKey"] = apiKey;
            if (!string.IsNullOrEmpty(model)) p["model"] = model;
            var r = (Dictionary<string, object>)Call("ocr.test", p);
            return new KeyValuePair<bool, string>((bool)r["ok"], (string)r["message"]);
        }

        public string Chord(string keys) { return (string)((Dictionary<string, object>)Call("cells.chord", new Dictionary<string, object> { { "keys", keys } }))["cell"]; }

        private static int Int(object o) { return Convert.ToInt32(o, CultureInfo.InvariantCulture); }
        private static string[] Strings(object o) { var l = o as List<object>; return l == null ? new string[0] : l.Select(x => (string)x).ToArray(); }

        public void Dispose()
        {
            if (_pipe != null) { try { _pipe.Dispose(); } catch (IOException) { } }
            _pipe = null; _reader = null; _writer = null;
        }
    }

    /// <summary>Minimal JSON reader/writer (objects → Dictionary, arrays → List, numbers → long or double).</summary>
    public static class MiniJson
    {
        public static string Write(object v)
        {
            var sb = new StringBuilder();
            WriteValue(sb, v);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short) { sb.Append(Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float || v is decimal) { sb.Append(Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)); return; }
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                sb.Append('{'); bool first = true;
                foreach (var kv in dict) { if (!first) sb.Append(','); first = false; WriteString(sb, kv.Key); sb.Append(':'); WriteValue(sb, kv.Value); }
                sb.Append('}'); return;
            }
            var seq = v as System.Collections.IEnumerable;
            if (seq != null)
            {
                sb.Append('['); bool first = true;
                foreach (var x in seq) { if (!first) sb.Append(','); first = false; WriteValue(sb, x); }
                sb.Append(']'); return;
            }
            WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static object Parse(string json)
        {
            int i = 0;
            var v = ParseValue(json, ref i);
            SkipWs(json, ref i);
            if (i != json.Length) throw new FormatException("Trailing characters in JSON");
            return v;
        }

        private static void SkipWs(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++;
                SkipWs(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs(s, ref i);
                    var key = ParseString(s, ref i);
                    SkipWs(s, ref i);
                    if (s[i++] != ':') throw new FormatException("Expected ':'");
                    d[key] = ParseValue(s, ref i);
                    SkipWs(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("Expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++;
                SkipWs(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(ParseValue(s, ref i));
                    SkipWs(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("Expected ',' or ']'");
                }
            }
            if (c == '"') return ParseString(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            var num = s.Substring(start, i - start);
            if (num.Length == 0) throw new FormatException("Unexpected character '" + c + "'");
            long lv;
            if (long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out lv)) return lv;
            return double.Parse(num, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static string ParseString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("Expected string");
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: throw new FormatException("Bad escape \\" + e);
                }
            }
        }
    }
}
