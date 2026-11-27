namespace ThaiBraille.Core.Native;

/// <summary>A word-break span from ICU, with ICU's rule status (word kind).</summary>
public readonly record struct IcuSpan(int Start, int End, int RuleStatus)
{
    /// <summary>ICU UBRK_WORD_NONE range (spaces, punctuation): status 0..99.</summary>
    public bool IsNone => RuleStatus < 100;
}

/// <summary>
/// ICU word BreakIterator via P/Invoke. Windows 10 1903+ ships icu.dll with unversioned exports;
/// Linux ships libicuuc.so.NN with versioned exports (ubrk_open_74), both handled here.
/// </summary>
public static unsafe class Icu
{
    private const int UBRK_WORD = 1;
    private const int UBRK_DONE = -1;
    private static readonly object Gate = new();
    private static IntPtr _lib;
    private static delegate* unmanaged[Cdecl]<int, byte*, char*, int, int*, IntPtr> _open;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _first;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _next;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _ruleStatus;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _close;

    private static void Ensure()
    {
        if (_lib != IntPtr.Zero) return;
        var linux = new List<string> { "libicuuc.so" };
        for (int v = 90; v >= 60; v--) linux.Add($"libicuuc.so.{v}");
        _lib = NativeLoader.Load("ICU (icuuc)",
            OperatingSystem.IsWindows() ? new[] { "icu.dll", "icuuc.dll" } : linux.ToArray(), "TBS_ICUUC");
        _open = (delegate* unmanaged[Cdecl]<int, byte*, char*, int, int*, IntPtr>)NativeLoader.Export(_lib, "ubrk_open", true);
        _first = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "ubrk_first", true);
        _next = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "ubrk_next", true);
        _ruleStatus = (delegate* unmanaged[Cdecl]<IntPtr, int>)NativeLoader.Export(_lib, "ubrk_getRuleStatus", true);
        _close = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLoader.Export(_lib, "ubrk_close", true);
    }

    /// <summary>Splits text into ICU word-break spans (Thai uses ICU's dictionary-based breaker).</summary>
    public static List<IcuSpan> WordSpans(string text, string locale = "th")
    {
        var result = new List<IcuSpan>();
        if (text.Length == 0) return result;
        lock (Gate)
        {
            Ensure();
            var loc = System.Text.Encoding.ASCII.GetBytes(locale + "\0");
            fixed (char* p = text) fixed (byte* l = loc)
            {
                int status = 0;
                var it = _open(UBRK_WORD, l, p, text.Length, &status);
                if (status > 0 || it == IntPtr.Zero) throw new InvalidOperationException($"ICU ubrk_open failed with status {status}");
                try
                {
                    int s = _first(it);
                    for (int e = _next(it); e != UBRK_DONE; s = e, e = _next(it))
                        result.Add(new IcuSpan(s, e, _ruleStatus(it)));
                }
                finally { _close(it); }
            }
        }
        return result;
    }
}
