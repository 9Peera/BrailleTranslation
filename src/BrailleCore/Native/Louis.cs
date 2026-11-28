using System.Runtime.InteropServices;
using System.Text;

namespace ThaiBraille.Core.Native;

/// <summary>Result of one liblouis forward translation, with position maps in UTF-16 indices.</summary>
public sealed record LouisResult(string Cells, int[] InputPos, int[] OutputPos);

/// <summary>
/// Thin P/Invoke wrapper over liblouis (tested with 3.39.0). liblouis is not thread-safe,
/// so every call is serialised. Output is requested as Unicode braille (dotsIO | ucBrl).
/// </summary>
public static unsafe class Louis
{
    public const int ModeDotsIO = 0x04;
    public const int ModeUcBrl = 0x40;
    public const int ModeNoUndefined = 0x80;

    private static readonly object Gate = new();
    private static IntPtr _lib;
    private static delegate* unmanaged[Cdecl]<byte*, void*, int*, void*, int*, ushort*, byte*, int*, int*, int*, int, int> _translate;
    private static delegate* unmanaged[Cdecl]<byte*, void*, int*, void*, int*, ushort*, byte*, int*, int*, int*, int, int> _back;
    private static delegate* unmanaged[Cdecl]<byte*> _version;
    private static delegate* unmanaged[Cdecl]<int> _charSize;
    private static delegate* unmanaged[Cdecl]<void> _free;
    private static int _widechar;

    private static void Ensure()
    {
        if (_lib != IntPtr.Zero) return;
        _lib = NativeLoader.Load("liblouis",
            NativeLoader.PlatformNames("liblouis.dll", new[] { "liblouis.so.20", "liblouis.so" }, "liblouis.dylib"),
            "TBS_LIBLOUIS");
        _translate = (delegate* unmanaged[Cdecl]<byte*, void*, int*, void*, int*, ushort*, byte*, int*, int*, int*, int, int>)NativeLoader.Export(_lib, "lou_translate");
        _back = (delegate* unmanaged[Cdecl]<byte*, void*, int*, void*, int*, ushort*, byte*, int*, int*, int*, int, int>)NativeLoader.Export(_lib, "lou_backTranslate");
        _version = (delegate* unmanaged[Cdecl]<byte*>)NativeLoader.Export(_lib, "lou_version");
        _charSize = (delegate* unmanaged[Cdecl]<int>)NativeLoader.Export(_lib, "lou_charSize");
        _free = (delegate* unmanaged[Cdecl]<void>)NativeLoader.Export(_lib, "lou_free");
        _widechar = _charSize();
        if (_widechar != 2 && _widechar != 4) throw new NotSupportedException($"Unexpected liblouis widechar size {_widechar}");
    }

    public static string Version
    {
        get { lock (Gate) { Ensure(); return Marshal.PtrToStringUTF8((IntPtr)_version()) ?? "?"; } }
    }

    public static int WidecharSize { get { lock (Gate) { Ensure(); return _widechar; } } }

    /// <summary>Releases compiled tables (call after table files change on disk).</summary>
    public static void FreeTables() { lock (Gate) { if (_lib != IntPtr.Zero) _free(); } }

    public static LouisResult Translate(string tableList, string text, int mode = ModeDotsIO | ModeUcBrl)
    {
        lock (Gate)
        {
            Ensure();
            if (text.Length == 0) return new LouisResult("", Array.Empty<int>(), Array.Empty<int>());

            // Map UTF-16 indices to liblouis units (code points when widechar is 4 bytes).
            int[] unitToUtf16;
            int inLen;
            byte[] inBuf;
            if (_widechar == 2)
            {
                inLen = text.Length;
                inBuf = MemoryMarshal.AsBytes(text.AsSpan()).ToArray();
                unitToUtf16 = Enumerable.Range(0, inLen).ToArray();
            }
            else
            {
                var cps = new List<int>(); var map = new List<int>();
                for (int i = 0; i < text.Length; i++)
                {
                    map.Add(i);
                    if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    { cps.Add(char.ConvertToUtf32(text[i], text[i + 1])); i++; }
                    else cps.Add(text[i]);
                }
                inLen = cps.Count;
                inBuf = MemoryMarshal.AsBytes(cps.ToArray().AsSpan()).ToArray();
                unitToUtf16 = map.ToArray();
            }

            var tables = Encoding.UTF8.GetBytes(tableList + "\0");
            int capacity = inLen * 8 + 64;
            for (int attempt = 0; attempt < 4; attempt++, capacity *= 2)
            {
                var outBuf = new byte[capacity * _widechar];
                var outputPos = new int[inLen];
                var inputPos = new int[capacity];
                int inl = inLen, outl = capacity;
                int ok;
                fixed (byte* t = tables) fixed (byte* ib = inBuf) fixed (byte* ob = outBuf)
                fixed (int* op = outputPos) fixed (int* ip = inputPos)
                    ok = _translate(t, ib, &inl, ob, &outl, null, null, op, ip, null, mode);
                if (ok == 0) throw new InvalidOperationException($"liblouis could not translate with tables '{tableList}'. Check the table path.");
                if (inl < inLen && outl >= capacity) continue; // output buffer too small, retry

                var sb = new StringBuilder(outl);
                for (int k = 0; k < outl; k++)
                {
                    int cp = _widechar == 2 ? BitConverter.ToUInt16(outBuf, k * 2) : BitConverter.ToInt32(outBuf, k * 4);
                    sb.Append((char)cp); // ucBrl output is always U+28xx (BMP)
                }
                var inPosUtf16 = new int[outl];
                for (int k = 0; k < outl; k++) inPosUtf16[k] = unitToUtf16[Math.Clamp(inputPos[k], 0, inLen - 1)];
                var outPosUtf16 = new int[text.Length];
                for (int u = 0; u < inLen; u++)
                {
                    int start = unitToUtf16[u], end = u + 1 < inLen ? unitToUtf16[u + 1] : text.Length;
                    for (int i = start; i < end; i++) outPosUtf16[i] = outputPos[u];
                }
                return new LouisResult(sb.ToString(), inPosUtf16, outPosUtf16);
            }
            throw new InvalidOperationException("liblouis output exceeded buffer limits.");
        }
    }

    /// <summary>Braille (Unicode cells U+2800–U+28FF) back to print text with liblouis lou_backTranslate.</summary>
    public static string BackTranslate(string tableList, string cells, int mode = ModeDotsIO | ModeUcBrl)
    {
        lock (Gate)
        {
            Ensure();
            if (cells.Length == 0) return "";
            int inLen = cells.Length;
            byte[] inBuf = _widechar == 2
                ? MemoryMarshal.AsBytes(cells.AsSpan()).ToArray()
                : MemoryMarshal.AsBytes(cells.Select(c => (int)c).ToArray().AsSpan()).ToArray();
            var tables = Encoding.UTF8.GetBytes(tableList + "\0");
            int capacity = inLen * 6 + 64;
            for (int attempt = 0; attempt < 4; attempt++, capacity *= 2)
            {
                var outBuf = new byte[capacity * _widechar];
                int inl = inLen, outl = capacity, ok;
                fixed (byte* t = tables) fixed (byte* ib = inBuf) fixed (byte* ob = outBuf)
                    ok = _back(t, ib, &inl, ob, &outl, null, null, null, null, null, mode);
                if (ok == 0) throw new InvalidOperationException($"liblouis could not back-translate with tables '{tableList}'.");
                if (inl < inLen && outl >= capacity) continue;
                var sb = new StringBuilder(outl);
                for (int k = 0; k < outl; k++)
                {
                    int cp = _widechar == 2 ? BitConverter.ToUInt16(outBuf, k * 2) : BitConverter.ToInt32(outBuf, k * 4);
                    if (cp > 0xFFFF) sb.Append(char.ConvertFromUtf32(cp)); else sb.Append((char)cp);
                }
                return sb.ToString();
            }
            throw new InvalidOperationException("liblouis output exceeded buffer limits.");
        }
    }
}
