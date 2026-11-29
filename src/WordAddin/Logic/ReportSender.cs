using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace ThaiBraille.WordAddin.Logic
{
    /// <summary>Opens a filled-in problem report: the mail program if there is one, else Gmail in the browser.</summary>
    public static class ReportSender
    {
        private static readonly string[] Browsers = { "chrome", "msedgehtm", "firefox", "brave", "opera", "ie.http", "vivaldi", "html" };

        /// <summary>True when mailto: links open a mail program (Outlook, Thunderbird, Windows Mail), not a browser.</summary>
        public static bool HasMailProgram()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\mailto\UserChoice"))
                {
                    var prog = k == null ? null : k.GetValue("ProgId") as string;
                    if (!string.IsNullOrEmpty(prog)) return !IsBrowser(prog);
                }
                using (var c = Registry.ClassesRoot.OpenSubKey(@"mailto\shell\open\command"))
                {
                    var cmd = c == null ? null : c.GetValue("") as string;
                    return !string.IsNullOrEmpty(cmd) && !IsBrowser(cmd);
                }
            }
            catch { return false; }
        }

        public static bool IsBrowser(string progIdOrCommand)
        {
            var s = (progIdOrCommand ?? "").ToLowerInvariant();
            foreach (var b in Browsers) if (s.Contains(b)) return true;
            return false;
        }

        public static void Open(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}
