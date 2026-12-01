using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ThaiBraille.Client;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>What a package is: written by CI as version.json in the package, and as latest.json beside each release.</summary>
    public sealed class BuildStamp
    {
        public string Version = "", Commit = "", Built = "", Zip = "", Sha256 = "", Notes = "";

        public static BuildStamp Parse(string json)
        {
            var d = MiniJson.Parse((json ?? "").TrimStart('\uFEFF').Trim()) as Dictionary<string, object>;
            if (d == null) throw new FormatException("version.json is not an object");
            Func<string, string> s = k => { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; };
            return new BuildStamp { Version = s("version"), Commit = s("commit"), Built = s("built"), Zip = s("zip"), Sha256 = s("sha256").ToLowerInvariant(), Notes = s("notes") };
        }

        public static BuildStamp Load(string path)
        {
            try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; } catch { return null; }
        }

        public DateTime BuiltUtc
        {
            get
            {
                DateTime t;
                return DateTime.TryParse(Built, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t : DateTime.MinValue;
            }
        }

        public string ShortCommit { get { return Commit.Length > 7 ? Commit.Substring(0, 7) : Commit; } }

        public string Describe()
        {
            var when = BuiltUtc == DateTime.MinValue ? "" : BuiltUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", new CultureInfo("th-TH"));
            return ("รุ่น " + Version + (when.Length > 0 ? " วันที่ " + when : "") + (ShortCommit.Length > 0 ? " (" + ShortCommit + ")" : "")).Trim();
        }
    }

    /// <summary>Deciding whether a release is newer than what is installed, and checking what was downloaded.</summary>
    public static class Updates
    {
        public const string Repo = "9Peera/BrailleTranslation";
        public const string ReleasesApi = "https://api.github.com/repos/" + Repo + "/releases?per_page=10";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
        public const string StampAsset = "latest.json";
        public static readonly TimeSpan Every = TimeSpan.FromDays(7);

        /// <summary>A newer version number, or the same version built later from another commit (a refreshed release).</summary>
        public static bool IsNewer(BuildStamp installed, BuildStamp latest)
        {
            if (latest == null || string.IsNullOrEmpty(latest.Version)) return false;
            if (installed == null || string.IsNullOrEmpty(installed.Version)) return true;   // a build without a stamp (made by hand)
            int c = CompareVersions(latest.Version, installed.Version);
            if (c != 0) return c > 0;
            if (!string.IsNullOrEmpty(latest.Commit) && string.Equals(latest.Commit, installed.Commit, StringComparison.OrdinalIgnoreCase)) return false;
            return latest.BuiltUtc > installed.BuiltUtc;
        }

        /// <summary>1.10.0 &gt; 1.9.2; 0.2.0 &gt; 0.2.0-beta.</summary>
        public static int CompareVersions(string a, string b)
        {
            Func<string, Tuple<int[], string>> split = v =>
            {
                v = (v ?? "").Trim().TrimStart('v', 'V');
                int dash = v.IndexOf('-');
                var pre = dash >= 0 ? v.Substring(dash + 1) : "";
                var nums = (dash >= 0 ? v.Substring(0, dash) : v).Split('.').Select(x => { int n; return int.TryParse(x, out n) ? n : 0; }).ToArray();
                return Tuple.Create(nums, pre);
            };
            var x1 = split(a); var y1 = split(b);
            for (int i = 0; i < Math.Max(x1.Item1.Length, y1.Item1.Length); i++)
            {
                int p = i < x1.Item1.Length ? x1.Item1[i] : 0, q = i < y1.Item1.Length ? y1.Item1[i] : 0;
                if (p != q) return p.CompareTo(q);
            }
            if (x1.Item2 == y1.Item2) return 0;
            if (x1.Item2.Length == 0) return 1;
            if (y1.Item2.Length == 0) return -1;
            return string.CompareOrdinal(x1.Item2, y1.Item2);
        }

        public sealed class ReleaseInfo
        {
            public string Tag = "", Name = "", StampUrl = "", ZipUrl = "", Page = "";
            public bool Prerelease;
        }

        /// <summary>The newest published release (pre-releases too: the 0.x versions are pre-releases) that has a latest.json.</summary>
        public static ReleaseInfo PickRelease(string releasesJson)
        {
            var list = MiniJson.Parse((releasesJson ?? "").TrimStart('\uFEFF').Trim()) as List<object>;
            if (list == null) return null;
            foreach (var o in list.OfType<Dictionary<string, object>>())
            {
                if (Truthy(o, "draft")) continue;
                var assets = (o.ContainsKey("assets") ? o["assets"] as List<object> : null) ?? new List<object>();
                var r = new ReleaseInfo
                {
                    Tag = Str(o, "tag_name"), Name = Str(o, "name"), Page = Str(o, "html_url"), Prerelease = Truthy(o, "prerelease"),
                };
                foreach (var a in assets.OfType<Dictionary<string, object>>())
                {
                    var name = Str(a, "name");
                    if (name == StampAsset) r.StampUrl = Str(a, "browser_download_url");
                    else if (name.StartsWith("ThaiBrailleStudio-Windows-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) r.ZipUrl = Str(a, "browser_download_url");
                }
                if (r.StampUrl.Length > 0 && r.ZipUrl.Length > 0) return r;
            }
            return null;
        }

        public static string Sha256Of(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return string.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2")));
        }

        /// <summary>The hash of a file named in a SHA256SUMS.txt ("&lt;hash&gt;  &lt;name&gt;" per line), or null.</summary>
        public static string HashIn(string sums, string fileName)
        {
            foreach (var line in (sums ?? "").Split('\n'))
            {
                var t = line.Trim();
                int sp = t.IndexOf(' ');
                if (sp <= 0) continue;
                var name = t.Substring(sp).Trim().TrimStart('*');
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return t.Substring(0, sp).ToLowerInvariant();
            }
            return null;
        }

        public static bool Due(string lastCheck, DateTime today)
        {
            DateTime last;
            if (!DateTime.TryParseExact(lastCheck ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out last)) return true;
            return today.Date - last.Date >= Every;
        }

        private static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
        private static bool Truthy(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
    }
}
