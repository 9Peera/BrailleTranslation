using System.Text;

namespace ThaiBraille.Core.Diagnostics;

/// <summary>
/// A small error log shared by every program (%LOCALAPPDATA%\ThaiBrailleStudio\logs\errors.log, or $TBS_HOME/logs),
/// so a problem report can include what went wrong just before. Kept under 512 KB (the older half goes to errors.old.log).
/// </summary>
public static class ErrorLog
{
    private static readonly object Gate = new();

    public static string Home => Environment.GetEnvironmentVariable("TBS_HOME") is { Length: > 0 } h ? h
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThaiBrailleStudio");
    public static string Folder => Path.Combine(Home, "logs");
    public static string FilePath => Path.Combine(Folder, "errors.log");

    public static void Write(string source, string message, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    var old = Path.Combine(Folder, "errors.old.log");
                    File.Copy(FilePath, old, true);
                    File.WriteAllText(FilePath, "");
                }
                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(" [").Append(source).Append("] ")
                    .Append(OneLine(message));
                if (ex != null) line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(OneLine(ex.GetBaseException().Message))
                    .Append(" @ ").Append(OneLine(FirstFrame(ex)));
                File.AppendAllText(FilePath, line.Append('\n').ToString(), new UTF8Encoding(false));
            }
        }
        catch { }   // logging never breaks the program
    }

    /// <summary>The last <paramref name="n"/> lines of the log (newest last).</summary>
    public static List<string> Tail(int n)
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<string>();
            var lines = File.ReadAllLines(FilePath, Encoding.UTF8);
            return lines.Skip(Math.Max(0, lines.Length - n)).ToList();
        }
        catch { return new List<string>(); }
    }

    private static string OneLine(string s) => (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

    private static string FirstFrame(Exception ex)
    {
        var st = ex.GetBaseException().StackTrace ?? ex.StackTrace ?? "";
        var first = st.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return first.Length > 200 ? first[..200] : first;
    }
}
