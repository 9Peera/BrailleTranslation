using System.Text.Json;
using System.Text.Json.Serialization;
using ThaiBraille.Core.Native;

namespace ThaiBraille.Core.Corrections;

/// <summary>
/// SQLite-backed correction rules. One file per level: the user's own store (%AppData%) and,
/// optionally, a shared organisation store. Document-level rules travel with the document (JSON / .docx part).
/// </summary>
public sealed class CorrectionStore : IDisposable
{
    private readonly SqliteDb _db;
    public string Path { get; }

    public CorrectionStore(string path)
    {
        Path = path;
        _db = new SqliteDb(path);
        _db.Execute(@"CREATE TABLE IF NOT EXISTS rules(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            kind TEXT NOT NULL, source TEXT NOT NULL, result TEXT NOT NULL,
            tbl TEXT NOT NULL DEFAULT '*', table_version TEXT,
            scope TEXT NOT NULL, status TEXT NOT NULL,
            created_by TEXT, created_at TEXT NOT NULL, approved_by TEXT,
            uses INTEGER NOT NULL DEFAULT 0, note TEXT)");
        _db.Execute("CREATE INDEX IF NOT EXISTS ix_rules_source ON rules(source)");
        _db.Execute(@"CREATE TABLE IF NOT EXISTS history(
            id INTEGER PRIMARY KEY AUTOINCREMENT, rule_id INTEGER NOT NULL,
            action TEXT NOT NULL, before_json TEXT, at TEXT NOT NULL, by TEXT)");
    }

    /// <summary>Default per-user store location.</summary>
    public static string DefaultUserPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ThaiBrailleStudio", "corrections.db");

    public CorrectionRule Add(CorrectionRule r)
    {
        Validate(r);
        // One active rule per (source, table): a new rule replaces the old one (kept in history).
        foreach (var old in Find(r.Source).Where(o => o.Table == r.Table && o.Status != RuleStatus.Disabled))
            SetStatus(old.Id, RuleStatus.Disabled, r.CreatedBy, "replaced");
        var id = _db.Insert(@"INSERT INTO rules(kind,source,result,tbl,table_version,scope,status,created_by,created_at,approved_by,uses,note)
            VALUES(?,?,?,?,?,?,?,?,?,?,0,?)",
            r.Kind.ToString(), r.Source, r.Result, r.Table, r.TableVersion, r.Scope.ToString(), r.Status.ToString(),
            r.CreatedBy, r.CreatedAt.ToString("o"), r.ApprovedBy, r.Note);
        Log(id, "add", null, r.CreatedBy);
        return r with { Id = id };
    }

    public static void Validate(CorrectionRule r)
    {
        if (string.IsNullOrWhiteSpace(r.Source)) throw new ArgumentException("Source word is empty.");
        if (r.Source.Any(char.IsWhiteSpace)) throw new ArgumentException("Source must be a single word (no spaces).");
        if (r.Kind == RuleKind.Back && (!r.Source.All(Translation.BrailleCells.IsCell) || string.IsNullOrWhiteSpace(r.Result)))
            throw new ArgumentException("Reading-back rule: braille cells and the print text are needed.");
        if (r.Kind == RuleKind.Braille && !r.Result.All(Translation.BrailleCells.IsCell))
            throw new ArgumentException("Braille result must be Unicode braille cells.");
        if (r.Kind == RuleKind.Text && string.IsNullOrWhiteSpace(r.ResultPlain))
            throw new ArgumentException("Text result is empty.");
    }

    public List<CorrectionRule> All(bool includeDisabled = false)
    {
        var list = new List<CorrectionRule>();
        _db.Query("SELECT * FROM rules" + (includeDisabled ? "" : " WHERE status <> 'Disabled'") + " ORDER BY source",
            Array.Empty<object?>(), row => list.Add(Read(row)));
        return list;
    }

    public List<CorrectionRule> Find(string source)
    {
        var list = new List<CorrectionRule>();
        _db.Query("SELECT * FROM rules WHERE source = ?", new object?[] { source }, row => list.Add(Read(row)));
        return list;
    }

    public CorrectionRule? Get(long id)
    {
        CorrectionRule? r = null;
        _db.Query("SELECT * FROM rules WHERE id = ?", new object?[] { id }, row => r = Read(row));
        return r;
    }

    public void SetStatus(long id, RuleStatus status, string? by = null, string? why = null)
    {
        var before = Get(id);
        _db.Execute("UPDATE rules SET status = ?, approved_by = CASE WHEN ? = 'Active' THEN ? ELSE approved_by END WHERE id = ?",
            status.ToString(), status.ToString(), by, id);
        Log(id, why ?? $"status:{status}", before, by);
    }

    public void RecordUses(IEnumerable<long> ids)
    {
        foreach (var g in ids.GroupBy(x => x))
            _db.Execute("UPDATE rules SET uses = uses + ? WHERE id = ?", g.Count(), g.Key);
    }

    public List<(long RuleId, string Action, string At, string? By)> History(long id)
    {
        var list = new List<(long, string, string, string?)>();
        _db.Query("SELECT rule_id, action, at, by FROM history WHERE rule_id = ? ORDER BY id", new object?[] { id },
            row => list.Add((row.Int64(0), row.Text(1)!, row.Text(2)!, row.Text(3))));
        return list;
    }

    private void Log(long id, string action, CorrectionRule? before, string? by) =>
        _db.Execute("INSERT INTO history(rule_id, action, before_json, at, by) VALUES(?,?,?,?,?)",
            id, action, before is null ? null : JsonSerializer.Serialize(before, Json), DateTimeOffset.UtcNow.ToString("o"), by);

    private static CorrectionRule Read(SqliteDb.Row r) => new()
    {
        Id = r.Int64(0),
        Kind = Enum.Parse<RuleKind>(r.Text(1)!),
        Source = r.Text(2)!,
        Result = r.Text(3)!,
        Table = r.Text(4) ?? "*",
        TableVersion = r.Text(5),
        Scope = Enum.Parse<RuleScope>(r.Text(6)!),
        Status = Enum.Parse<RuleStatus>(r.Text(7)!),
        CreatedBy = r.Text(8),
        CreatedAt = DateTimeOffset.Parse(r.Text(9)!, System.Globalization.CultureInfo.InvariantCulture),
        ApprovedBy = r.Text(10),
        Uses = r.Int64(11),
        Note = r.Text(12),
    };

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public void ExportJson(string path) => File.WriteAllText(path, JsonSerializer.Serialize(All(), Json));

    /// <summary>Imports rules from JSON; returns how many were added.</summary>
    public int ImportJson(string path, RuleScope? forceScope = null, string? by = null)
    {
        var rules = JsonSerializer.Deserialize<List<CorrectionRule>>(File.ReadAllText(path), Json) ?? new();
        foreach (var r in rules) Add(r with { Id = 0, Scope = forceScope ?? r.Scope, CreatedBy = r.CreatedBy ?? by });
        return rules.Count;
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>
/// Merges rules from several levels into the set used for one translation.
/// Precedence (design doc 13): once > document > user > organisation; only Active rules for the current table.
/// </summary>
public sealed class RuleSet
{
    private readonly Dictionary<string, CorrectionRule> _bySource = new();
    public IReadOnlyCollection<CorrectionRule> Rules => _bySource.Values;

    public static RuleSet Build(string table, params IEnumerable<CorrectionRule>[] levels)
    {
        var set = new RuleSet();
        foreach (var r in levels.SelectMany(x => x)
                     .Where(r => r.Status == RuleStatus.Active && r.Kind != RuleKind.Back && r.AppliesTo(table))
                     .OrderBy(r => r.Scope)              // organisation first, narrower scopes overwrite
                     .ThenBy(r => r.Table == "*" ? 0 : 1) // table-specific beats generic
                     .ThenBy(r => r.CreatedAt))
            set._bySource[r.Source] = r;
        return set;
    }

    public static List<CorrectionRule> LoadJson(string path) =>
        JsonSerializer.Deserialize<List<CorrectionRule>>(File.ReadAllText(path), CorrectionStore.Json) ?? new();

    public IReadOnlyList<Segmentation.ForcedWord> ForcedWords() => _bySource.Values.Select(r => r.ToForcedWord()).ToList();
}
