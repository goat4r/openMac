using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenMac.FileDialog
{
    /// <summary>
    ///     Shows one Open or Save dialog for OpenMAC and writes the chosen path to standard output (UTF-8).
    ///     Arguments: open|save ownerHandle title filter defaultExtension. The filter uses "Name|*.ext|..." separators.
    ///     Exit codes: 0 chosen, 1 cancelled, 2 bad arguments or dialog error.
    /// </summary>
    internal static class Program
    {
        private const int OFN_OVERWRITEPROMPT = 0x2, OFN_HIDEREADONLY = 0x4, OFN_PATHMUSTEXIST = 0x800,
            OFN_FILEMUSTEXIST = 0x1000, OFN_EXPLORER = 0x80000;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 5 || (args[0] != "open" && args[0] != "save") || !long.TryParse(args[1], out var owner))
            {
                return 2;
            }

            var save = args[0] == "save";
            const int capacity = 32768;
            var buffer = Marshal.AllocHGlobal(capacity * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                var ofn = new OPENFILENAME
                {
                    lStructSize = Marshal.SizeOf(typeof(OPENFILENAME)),
                    hwndOwner = new IntPtr(owner),
                    lpstrFilter = args[3].Replace('|', '\0') + "\0\0",
                    nFilterIndex = 1,
                    lpstrFile = buffer,
                    nMaxFile = capacity,
                    lpstrTitle = args[2],
                    lpstrDefExt = args[4],
                    // TMAC's Save dialogs hide the read-only box; its Open dialogs show the "Open as read-only" split button.
                    Flags = OFN_EXPLORER | (save ? OFN_OVERWRITEPROMPT | OFN_HIDEREADONLY : OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST),
                };
                var ok = save ? GetSaveFileNameW(ref ofn) : GetOpenFileNameW(ref ofn);
                if (!ok)
                {
                    return CommDlgExtendedError() == 0 ? 1 : 2;
                }

                using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                output.Write(Marshal.PtrToStringUni(buffer));
                return 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAME
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public string? lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public IntPtr lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool GetSaveFileNameW(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll")]
        private static extern int CommDlgExtendedError();
    }
}
