using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ThaiBraille.WordAddin
{
    /// <summary>
    /// Sends bytes to a Windows print queue unchanged (datatype RAW). Braille embossers such as Index
    /// Everest-D, Basic-D, 4X4 PRO and FanFold-D emboss BRF text sent this way, through the Index driver or a
    /// "Generic / Text Only" queue on the embosser's USB or network port.
    /// </summary>
    public static class RawPrinter
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class DOCINFO
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
            [MarshalAs(UnmanagedType.LPWStr)] public string pOutputFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
        }

        [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool OpenPrinter(string name, out IntPtr h, IntPtr defaults);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr h);
        [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern int StartDocPrinter(IntPtr h, int level, [In] DOCINFO di);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr h);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr h, byte[] data, int count, out int written);

        public static void Send(string printer, string docName, byte[] data)
        {
            IntPtr h;
            if (!OpenPrinter(printer, out h, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error(), "เปิดเครื่องพิมพ์ไม่ได้: " + printer);
            try
            {
                if (StartDocPrinter(h, 1, new DOCINFO { pDocName = docName, pDataType = "RAW" }) == 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "เริ่มงานพิมพ์ไม่ได้");
                try
                {
                    if (!StartPagePrinter(h)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    int written;
                    if (!WritePrinter(h, data, data.Length, out written) || written != data.Length)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "ส่งข้อมูลไปเครื่องพิมพ์ไม่ครบ");
                    EndPagePrinter(h);
                }
                finally { EndDocPrinter(h); }
            }
            finally { ClosePrinter(h); }
        }
    }
}
