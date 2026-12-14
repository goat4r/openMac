using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's Open and Save dialogs. Only a 32-bit process that calls GetOpenFileName / GetSaveFileName without GDI+
    ///     draws their shell icons exactly like TMAC: a 64-bit or a Windows Forms dialog blends about 1000 icon pixels
    ///     differently (VM, December 7). OpenMAC stays AnyCPU and runs OpenMAC.FileDialog.exe (x86) for them, owned by its
    ///     window, and falls back to the Windows Forms dialogs when the helper is missing or fails. The helper is x86\OpenMAC.exe:
    ///     Windows keeps the dialogs' last folder and pane state per executable name.
    /// </summary>
    internal static class TmacFileDialog
    {
        public static string? Save(IWin32Window owner, string title, string filter, string defaultExtension)
            => Show(owner, save: true, title, filter, defaultExtension);

        public static string? Open(IWin32Window owner, string title, string filter, string defaultExtension)
            => Show(owner, save: false, title, filter, defaultExtension);

        private static string? Show(IWin32Window owner, bool save, string title, string filter, string defaultExtension)
        {
            var helper = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "x86", "OpenMAC.exe");
            if (File.Exists(helper))
            {
                try
                {
                    var start = new ProcessStartInfo(helper)
                    {
                        Arguments = string.Join(" ", save ? "save" : "open", owner.Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
                            Quote(title), Quote(filter), Quote(defaultExtension)),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        StandardOutputEncoding = new UTF8Encoding(false),
                        CreateNoWindow = true,
                    };
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("The file dialog did not start.");
                    // Let the helper's dialog take the foreground, so it is drawn active (frame and shadow) like TMAC's.
                    AllowSetForegroundWindow(process.Id);
                    var output = process.StandardOutput.ReadToEndAsync();
                    // Modal like TMAC's: the owner is disabled without greying its controls, and keeps painting.
                    EnableWindow(owner.Handle, false);
                    try
                    {
                        while (!process.WaitForExit(15))
                        {
                            Application.DoEvents();
                        }
                    }
                    finally
                    {
                        EnableWindow(owner.Handle, true);
                        SetForegroundWindow(owner.Handle);
                    }

                    var path = output.Result;
                    switch (process.ExitCode)
                    {
                        case 0 when path.Length > 0:
                            return path;
                        case 1:
                            return null;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
                {
                    // Fall back to the Windows Forms dialog below.
                }
            }

            using FileDialog dialog = save
                ? new SaveFileDialog { OverwritePrompt = true, AddExtension = true }
                : new OpenFileDialog { CheckFileExists = true, ShowReadOnly = true };
            dialog.Title = title;
            dialog.Filter = filter;
            dialog.DefaultExt = defaultExtension;
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        }

        private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr window, bool enable);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);
    }
}
