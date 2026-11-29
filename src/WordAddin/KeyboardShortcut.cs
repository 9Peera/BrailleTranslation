using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ThaiBraille.WordAddin.Logic;

namespace ThaiBraille.WordAddin
{
    /// <summary>
    /// A keyboard shortcut inside Word (a COM add-in cannot add one through the ribbon): a keyboard hook on Word's own
    /// UI thread that reacts only while a document window is in front. The action runs after the key is handled.
    /// </summary>
    public sealed class KeyboardShortcut : IDisposable
    {
        private const int WH_KEYBOARD = 2;
        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        private readonly HookProc _proc;          // kept alive while the hook is installed
        private readonly Func<string> _shortcut;  // current setting, e.g. "Ctrl+Alt+Shift+P"
        private readonly Action _action;
        private IntPtr _hook;
        private string _parsedFrom;
        private KeyShortcut.Mods _mods;
        private int _key;

        public KeyboardShortcut(Func<string> shortcut, Action action)
        {
            _shortcut = shortcut; _action = action; _proc = Proc;
            _hook = SetWindowsHookEx(WH_KEYBOARD, _proc, IntPtr.Zero, GetCurrentThreadId());
        }

        private IntPtr Proc(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                long lp = lParam.ToInt64();
                bool down = (lp & 0x80000000L) == 0, repeat = (lp & 0x40000000L) != 0;
                if (code == 0 && down && !repeat && Matches((int)wParam.ToInt64()) && WordInFront())
                {
                    var t = new Timer { Interval = 1 };
                    t.Tick += (o, e) => { t.Stop(); t.Dispose(); _action(); };
                    t.Start();
                    return new IntPtr(1);   // the key is ours: Word does not see it
                }
            }
            catch { }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        private bool Matches(int vk)
        {
            var s = _shortcut() ?? "";
            if (s != _parsedFrom)
            {
                _parsedFrom = s;
                if (!KeyShortcut.TryParse(s, out _mods, out _key)) _key = 0;
            }
            if (_key == 0 || vk != _key) return false;
            bool ctrl = GetKeyState(0x11) < 0, alt = GetKeyState(0x12) < 0, shift = GetKeyState(0x10) < 0;
            return ctrl == ((_mods & KeyShortcut.Mods.Ctrl) != 0) && alt == ((_mods & KeyShortcut.Mods.Alt) != 0) && shift == ((_mods & KeyShortcut.Mods.Shift) != 0);
        }

        private static bool WordInFront()
        {
            var sb = new StringBuilder(64);
            GetClassName(GetForegroundWindow(), sb, sb.Capacity);
            return sb.ToString() == "OpusApp";
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        }
    }
}
