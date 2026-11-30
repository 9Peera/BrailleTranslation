using ThaiBraille.Core.Corrections;
using ThaiBraille.WordAddin.Logic;

/// <summary>Phase 3: team corrections, batch page ranges, updates, backups.</summary>
static class TeamBatchTests
{
    public static void Run(T t)
    {
        string Tmp() { var d = Path.Combine(Path.GetTempPath(), "tbs-test-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(d); return d; }
        CorrectionRule Rule(string w, string cells, string table = "th-g1.utb") => new() { Kind = RuleKind.Braille, Source = w, Result = cells, Table = table, Scope = RuleScope.User };

        t.Test("team corrections: propose → approve → in team-rules.json at organisation level; own corrections still win", () =>
        {
            var dir = Tmp();
            var team = new TeamRules(dir);
            T.Eq(0, team.Approved().Count);
            T.Eq(2, team.Propose(new[] { Rule("กขค", "⠛⠥"), Rule("ขคง", "⠅") }, "ann"));
            T.Eq(0, team.Propose(Array.Empty<CorrectionRule>(), "ann"));
            var props = team.Proposals();
            T.Eq(2, props.Count);
            T.True(props.All(p => p.Who == "ann" && p.TeamResult == null && p.Rule.Status == RuleStatus.PendingApproval), "pending");
            T.Eq(1, team.Decide(props.Where(p => p.Rule.Source == "กขค").Select(p => (p.File, p.Rule)), true, "boss"));
            var ok = team.Approved();
            T.Eq(1, ok.Count);
            T.True(ok[0].Scope == RuleScope.Organization && ok[0].ApprovedBy == "boss" && ok[0].Status == RuleStatus.Active, "approved rule");
            T.Eq(1, team.Proposals().Count);
            team.Decide(team.Proposals().Select(p => (p.File, p.Rule)), false, "boss");
            T.Eq(0, team.Proposals().Count);
            T.True(!File.Exists(Path.Combine(dir, "proposals", "ann.json")), "empty proposal file removed");
            // proposing what the team already has is not sent again; a different result is
            T.Eq(0, team.Propose(new[] { Rule("กขค", "⠛⠥") }, "bob"));
            T.Eq(1, team.Propose(new[] { Rule("กขค", "⠛") }, "bob"));
            T.Eq("⠛⠥", team.Proposals()[0].TeamResult);
            // layers: the team (organisation) first, a person's own correction overrides it
            var set = RuleSet.Build("th-g1.utb", team.Approved(), new[] { Rule("กขค", "⠿") });
            T.Eq("⠿", set.Rules.Single(r => r.Source == "กขค").Result);
            T.True(team.Remove(Rule("กขค", "")), "removed");
            T.Eq(0, team.Approved().Count);
            T.Eq(0, new TeamRules(Path.Combine(dir, "missing")).Approved().Count);
            Directory.Delete(dir, true);
        });

        t.Test("listed table rows wrap inside the width at the runover indent (a long Thai phrase)", () =>
        {
            var cells = new string('⠁', 7) + "⠀" + new string('⠃', 27) + "⠀" + new string('⠉', 40);
            var lines = ThaiBraille.Core.Formatting.Tables.Wrap(cells, 30, 2, 4);
            T.True(lines.All(l => l.Length <= 30), string.Join(" | ", lines.Select(l => l.Length)));
            T.Eq(cells.Count(c => c != '⠀'), lines.Sum(l => l.Count(c => c != '⠀')));
        });

        t.Test("page ranges: all, from a page on, chosen pages, braille page labels", () =>
        {
            T.Eq(5, PageRange.Parse("", 5).Count);
            T.Eq(5, PageRange.Parse("ทั้งหมด", 5).Count);
            T.Eq("2,3,4", string.Join(",", PageRange.Parse("3-", 5)));
            T.Eq("0,2,6,7,8", string.Join(",", PageRange.Parse("3, 1, 7-9, 3", 10)));
            T.Eq("0,1", string.Join(",", PageRange.Parse("-2", 5)));
            T.Eq("2", string.Join(",", PageRange.Parse("หน้า 3", 5)));
            var labels = new[] { "", "ก2", "1", "2", "3" };
            T.Eq("1", string.Join(",", PageRange.Parse("ก2", 5, labels)));
            T.Eq("3,4", string.Join(",", PageRange.Parse("2-", 5, labels)));
            T.Throws(() => PageRange.Parse("9", 5));
            T.Throws(() => PageRange.Parse("4-2", 5));
            T.Throws(() => PageRange.Parse("abc", 5));
            T.Eq("หน้า 3–5 (3 หน้า)", PageRange.Describe(PageRange.Parse("3-", 5), 5));
            T.Eq("ทั้งหมด 5 หน้า", PageRange.Describe(PageRange.Parse("", 5), 5));
        });

        t.Test("BRF pages: split on form feeds and keep only the chosen pages", () =>
        {
            var brf = "A1\r\nA2\r\n\fB1\r\n\fC1\r\n\f";
            T.Eq(3, BrfPages.Split(brf).Count);
            T.Eq("B1\r\n\f", BrfPages.Select(brf, new[] { 1 }));
            T.Eq("A1\r\nA2\r\n\fC1\r\n\f", BrfPages.Select(brf, new[] { 0, 2 }));
            T.Eq("", BrfPages.Select(brf, new[] { 7 }));
        });

        t.Test("batch list: inputs of a folder, output names, saved and read back", () =>
        {
            var dir = Tmp(); var outDir = Path.Combine(dir, "out"); Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "a.docx"), ""); File.WriteAllText(Path.Combine(dir, "~$a.docx"), "");
            File.WriteAllText(Path.Combine(dir, "b.txt"), ""); File.WriteAllText(Path.Combine(dir, "c.brf"), ""); File.WriteAllText(Path.Combine(dir, "sub", "a.txt"), "");
            T.Eq(2, BatchList.FilesIn(dir, false).Count);
            var all = BatchList.FilesIn(dir, true);
            T.Eq(3, all.Count);
            var taken = new List<string>();
            var names = all.Select(f => Path.GetFileName(BatchList.OutputFor(f, outDir, taken))).ToList();
            T.True(names.Contains("a.brf") && names.Contains("a (2).brf") && names.Contains("b.brf"), string.Join(",", names));
            var items = new List<BatchItem> { new() { Source = all[0], Brf = "x.brf", Pages = 12, Status = "พิมพ์แล้ว", Printed = "1-5\tx", PrintedAt = "2026-12-01 10:00" } };
            BatchList.Save(outDir, items);
            var back = BatchList.Load(outDir);
            T.Eq(1, back.Count);
            T.Eq(12, back[0].Pages); T.Eq("1-5 x", back[0].Printed); T.Eq("พิมพ์แล้ว", back[0].Status);
            Directory.Delete(dir, true);
        });

        t.Test("updates: version order, refreshed release of the same version, release choice, SHA256SUMS", () =>
        {
            T.True(Updates.CompareVersions("0.10.0", "0.9.9") > 0, "0.10 > 0.9");
            T.True(Updates.CompareVersions("v0.2.0", "0.2.0-beta") > 0, "release > beta");
            T.Eq(0, Updates.CompareVersions("0.2", "0.2.0"));
            var installed = BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"aaa\",\"built\":\"2026-11-30T23:22:00Z\"}");
            T.True(!Updates.IsNewer(installed, BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"aaa\",\"built\":\"2026-12-05T00:00:00Z\"}")), "same commit");
            T.True(Updates.IsNewer(installed, BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"bbb\",\"built\":\"2026-12-05T00:00:00Z\"}")), "refreshed");
            T.True(!Updates.IsNewer(installed, BuildStamp.Parse("{\"version\":\"0.2.0\",\"commit\":\"ccc\",\"built\":\"2026-11-01T00:00:00Z\"}")), "older build");
            T.True(Updates.IsNewer(installed, BuildStamp.Parse("{\"version\":\"0.3.0\"}")), "new version");
            T.True(!Updates.IsNewer(installed, BuildStamp.Parse("{\"version\":\"0.1.9\",\"built\":\"2027-01-01T00:00:00Z\"}")), "lower version");
            T.True(Updates.IsNewer(null, installed), "unstamped install");
            var json = "[{\"tag_name\":\"v0.3.0\",\"draft\":true,\"assets\":[]}," +
                       "{\"tag_name\":\"v0.2.0\",\"prerelease\":true,\"html_url\":\"https://x/r\",\"assets\":[" +
                       "{\"name\":\"latest.json\",\"browser_download_url\":\"https://x/latest.json\"}," +
                       "{\"name\":\"ThaiBrailleStudio-Windows-0.2.0.zip\",\"browser_download_url\":\"https://x/w.zip\"}]}]";
            var r = Updates.PickRelease(json);
            T.Eq("v0.2.0", r.Tag); T.Eq("https://x/w.zip", r.ZipUrl); T.True(r.Prerelease, "prerelease");
            T.Eq("abc123", Updates.HashIn("ffff  other.zip\nABC123  ThaiBrailleStudio-Windows-0.2.0.zip\n", "ThaiBrailleStudio-Windows-0.2.0.zip"));
            T.Eq(null, Updates.HashIn("", "x"));
            T.True(Updates.Due("", DateTime.Today) && Updates.Due("2026-11-20", new DateTime(2026, 12, 1)) && !Updates.Due("2026-11-28", new DateTime(2026, 12, 1)), "weekly");
            var f = Path.GetTempFileName(); File.WriteAllText(f, "abc");
            T.Eq("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Updates.Sha256Of(f));
            File.Delete(f);
        });

        t.Test("settings round trip is exact (backup and restore change nothing)", () =>
        {
            foreach (var s0 in new[] { new AddinSettings(), new AddinSettings { Table = "th-g2.ctb", Width = 30, HAlign = "Right", TeamFolder = "x" } })
            {
                var a = s0.ToDictionary();
                var b = AddinSettings.FromDictionary(Backup.Merge(a, a)).ToDictionary();
                var diff = a.Keys.Union(b.Keys).Where(k => !a.ContainsKey(k) || !b.ContainsKey(k) || a[k] != b[k]).Select(k => k + ": " + (a.ContainsKey(k) ? a[k] : "-") + " → " + (b.ContainsKey(k) ? b[k] : "-")).ToList();
                T.True(diff.Count == 0, string.Join("; ", diff));
            }
        });

        t.Test("backup: settings and corrections round trip; no API key; this computer's settings stay", () =>
        {
            var dir = Tmp(); var zip = Path.Combine(dir, Backup.DefaultName(new DateTime(2026, 12, 1)));
            T.Eq("ThaiBrailleStudio-2026-12-01.tbsbackup", Path.GetFileName(zip));
            var s = new AddinSettings { Table = "th-g2.ctb", RunningHead = "หัว\tกระดาษ\nสอง", Embosser = "Index A", TeamFolder = @"\\server\braille" }.ToDictionary();
            s["OcrApiKey"] = "secret";
            Backup.Write(zip, s, "[{\"source\":\"กขค\"}]", "เครื่อง A");
            var c = Backup.Read(zip);
            T.True(!c.Settings.ContainsKey("OcrApiKey"), "no key");
            T.True(c.Settings.ContainsKey("HeaderShortcut"), "shortcuts are kept");
            T.Eq("หัว\tกระดาษ\nสอง", c.Settings["RunningHead"]);
            T.Eq("[{\"source\":\"กขค\"}]", c.RulesJson);
            T.Eq("เครื่อง A", c.About);
            var merged = Backup.Merge(new AddinSettings { Embosser = "Index B" }.ToDictionary(), c.Settings);
            var restored = AddinSettings.FromDictionary(merged);
            T.Eq("th-g2.ctb", restored.Table); T.Eq("Index B", restored.Embosser); T.Eq(@"\\server\braille", restored.TeamFolder);
            File.WriteAllText(Path.Combine(dir, "bad.tbsbackup"), "x");
            T.Throws(() => Backup.Read(Path.Combine(dir, "bad.tbsbackup")));
            Directory.Delete(dir, true);
        });
    }
}
