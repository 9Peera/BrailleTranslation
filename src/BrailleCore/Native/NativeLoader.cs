using System.Runtime.InteropServices;

namespace ThaiBraille.Core.Native;

/// <summary>
/// Finds native libraries (liblouis, ICU, SQLite) across Windows and Linux without NuGet packages.
/// Windows 10 1903+ ships icu.dll and winsqlite3.dll, so only liblouis has to be bundled there.
/// </summary>
internal static class NativeLoader
{
    public static IntPtr Load(string what, IEnumerable<string> candidates, string? envOverride)
    {
        var tried = new List<string>();
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            var p = Environment.GetEnvironmentVariable(envOverride);
            if (!string.IsNullOrWhiteSpace(p))
            {
                if (NativeLibrary.TryLoad(p, out var h)) return h;
                tried.Add(p);
            }
        }
        var baseDir = AppContext.BaseDirectory;
        foreach (var name in candidates)
        {
            foreach (var path in new[] { Path.Combine(baseDir, name), Path.Combine(baseDir, "native", name), name })
            {
                if (NativeLibrary.TryLoad(path, out var h)) return h;
                tried.Add(path);
            }
        }
        throw new DllNotFoundException($"Cannot load {what}. Tried: {string.Join(", ", tried.Distinct())}" +
            (envOverride is null ? "" : $". Set {envOverride} to the library path."));
    }

    /// <summary>Gets an export, also trying ICU-style version suffixes such as ubrk_open_74.</summary>
    public static IntPtr Export(IntPtr lib, string name, bool versionSuffixes = false)
    {
        if (NativeLibrary.TryGetExport(lib, name, out var p)) return p;
        if (versionSuffixes)
        {
            for (int v = 90; v >= 50; v--)
                if (NativeLibrary.TryGetExport(lib, $"{name}_{v}", out p)) return p;
        }
        throw new EntryPointNotFoundException(name);
    }

    public static string[] PlatformNames(string windows, string[] linux, string? mac = null)
    {
        if (OperatingSystem.IsWindows()) return new[] { windows };
        if (OperatingSystem.IsMacOS() && mac is not null) return new[] { mac };
        return linux;
    }
}
