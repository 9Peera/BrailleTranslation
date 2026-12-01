using System.Text.Json;

namespace ThaiBraille.Core.Corrections;

/// <summary>
/// Corrections shared by a team (มูลนิธิ, a school) through a shared folder:
///   team-rules.json          — approved corrections, used by everyone (organisation level: own corrections win)
///   proposals/&lt;who&gt;.json     — corrections people send for approval
/// Files are written to a temporary name and moved into place, so a reader never sees half a file.
/// </summary>
public sealed class TeamRules
{
    public string Folder { get; }
    public string RulesPath => Path.Combine(Folder, "team-rules.json");
    public string ProposalsFolder => Path.Combine(Folder, "proposals");

    public TeamRules(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("ยังไม่ได้ตั้งโฟลเดอร์คำแก้ร่วม");
        Folder = folder;
    }

    private static readonly Dictionary<string, (DateTime Stamp, List<CorrectionRule> Rules)> Cache = new();

    /// <summary>The approved team corrections (cached until the file changes); empty when the folder is not reachable.</summary>
    public List<CorrectionRule> Approved()
    {
        try
        {
            if (!File.Exists(RulesPath)) return new();
            var stamp = File.GetLastWriteTimeUtc(RulesPath);
            lock (Cache)
                if (Cache.TryGetValue(RulesPath, out var c) && c.Stamp == stamp) return c.Rules;
            var rules = Read(RulesPath).Select(r => r with { Scope = RuleScope.Organization, Status = RuleStatus.Active }).ToList();
            lock (Cache) Cache[RulesPath] = (stamp, rules);
            return rules;
        }
        catch { return new(); }
    }

    /// <summary>Sends corrections for approval (merged into this person's proposal file). Returns how many are new.</summary>
    public int Propose(IEnumerable<CorrectionRule> rules, string who)
    {
        Directory.CreateDirectory(ProposalsFolder);
        var path = Path.Combine(ProposalsFolder, Safe(who) + ".json");
        var mine = File.Exists(path) ? Read(path) : new();
        var approved = Approved();
        int added = 0;
        foreach (var r in rules)
        {
            if (approved.Any(a => Same(a, r) && a.Result == r.Result)) continue;     // already the team's
            mine.RemoveAll(m => Same(m, r));
            mine.Add(r with { Id = 0, Scope = RuleScope.Organization, Status = RuleStatus.PendingApproval, CreatedBy = r.CreatedBy ?? who });
            added++;
        }
        Write(path, mine);
        return added;
    }

    public sealed record Proposal(string File, string Who, CorrectionRule Rule, string? TeamResult);

    /// <summary>Every proposal, with what the team list says now for the same word (null = new word).</summary>
    public List<Proposal> Proposals()
    {
        var list = new List<Proposal>();
        if (!Directory.Exists(ProposalsFolder)) return list;
        var approved = Approved();
        foreach (var f in Directory.GetFiles(ProposalsFolder, "*.json").OrderBy(f => f))
        {
            List<CorrectionRule> rules;
            try { rules = Read(f); } catch { continue; }
            foreach (var r in rules)
                list.Add(new Proposal(Path.GetFileName(f), Path.GetFileNameWithoutExtension(f), r,
                    approved.FirstOrDefault(a => Same(a, r))?.Result));
        }
        return list;
    }

    /// <summary>Approves (into team-rules.json) or rejects proposals; both take them out of the proposal files.</summary>
    public int Decide(IEnumerable<(string File, CorrectionRule Rule)> items, bool approve, string by)
    {
        var chosen = items.ToList();
        if (approve)
        {
            var team = File.Exists(RulesPath) ? Read(RulesPath) : new();
            foreach (var (_, r) in chosen)
            {
                team.RemoveAll(t => Same(t, r));
                team.Add(r with { Id = 0, Scope = RuleScope.Organization, Status = RuleStatus.Active, ApprovedBy = by });
            }
            Write(RulesPath, team.OrderBy(t => t.Source, StringComparer.Ordinal).ToList());
        }
        foreach (var g in chosen.GroupBy(c => c.File))
        {
            var path = Path.Combine(ProposalsFolder, g.Key);
            if (!File.Exists(path)) continue;
            var rest = Read(path);
            rest.RemoveAll(p => g.Any(c => Same(c.Rule, p) && c.Rule.Result == p.Result));
            if (rest.Count == 0) File.Delete(path); else Write(path, rest);
        }
        return chosen.Count;
    }

    /// <summary>Takes a word out of the team list.</summary>
    public bool Remove(CorrectionRule rule)
    {
        if (!File.Exists(RulesPath)) return false;
        var team = Read(RulesPath);
        int n = team.RemoveAll(t => Same(t, rule));
        if (n > 0) Write(RulesPath, team);
        return n > 0;
    }

    private static bool Same(CorrectionRule a, CorrectionRule b) => a.Kind == b.Kind && a.Source == b.Source && a.Table == b.Table;

    private static string Safe(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return string.IsNullOrWhiteSpace(s) ? "user" : s;
    }

    private static List<CorrectionRule> Read(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return JsonSerializer.Deserialize<List<CorrectionRule>>(File.ReadAllText(path), CorrectionStore.Json) ?? new(); }
            catch (IOException) when (attempt < 5) { Thread.Sleep(200); }
        }
    }

    private static void Write(string path, List<CorrectionRule> rules)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rules, CorrectionStore.Json));
        for (int attempt = 0; ; attempt++)
        {
            try { File.Move(tmp, path, overwrite: true); lock (Cache) Cache.Remove(path); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(200); }
        }
    }
}
