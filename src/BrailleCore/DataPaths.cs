namespace ThaiBraille.Core;

/// <summary>Locates the data folder (dictionaries, liblouis tables). Override with TBS_DATA.</summary>
public static class DataPaths
{
    private static string? _root;

    public static string Root
    {
        get
        {
            if (_root is not null) return _root;
            var env = Environment.GetEnvironmentVariable("TBS_DATA");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return _root = env;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "data");
                if (File.Exists(Path.Combine(candidate, "dict", "words_th.txt"))) return _root = candidate;
            }
            throw new DirectoryNotFoundException("Cannot find the data folder (data/dict/words_th.txt). Set TBS_DATA.");
        }
        set => _root = value;
    }

    public static string Dict(string file) => Path.Combine(Root, "dict", file);
    public static string Corpus(string file) => Path.Combine(Root, "corpus", file);
    public static string Tables => Path.Combine(Root, "tables");
    public static string Table(string file) => Path.Combine(Tables, file);
}
