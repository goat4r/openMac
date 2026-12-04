using System;
using System.Runtime.InteropServices;

namespace OpenMac.Setup
{
    internal static class WindowsInstallerUi
    {
        private const uint FullUi = 5;
        private const int DefaultInstallLevel = 0;
        private const int DefaultInstallState = 5;
        private static readonly IntPtr UnawareDpiContext = new IntPtr(-1);

        internal static int Install(string packagePath, string properties) =>
            Invoke(() => MsiInstallProductW(packagePath, properties));

        internal static int Remove(string productCode) =>
            Invoke(() => MsiConfigureProductExW(productCode, DefaultInstallLevel, DefaultInstallState, "REMOVE=ALL"));

        private static int Invoke(Func<uint> action)
        {
            // The reference wizard draws in 96-DPI coordinates. Hosting the MSI UI here
            // gives Windows the same bitmap scaling at higher display DPIs.
            var previousDpi = SetThreadDpiAwarenessContext(UnawareDpiContext);
            var previousOwner = IntPtr.Zero;
            var previousUi = MsiSetInternalUI(FullUi, ref previousOwner);
            try
            {
                return unchecked((int)action());
            }
            finally
            {
                MsiSetInternalUI(previousUi, ref previousOwner);
                if (previousDpi != IntPtr.Zero)
                {
                    SetThreadDpiAwarenessContext(previousDpi);
                }
            }
        }

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("msi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint MsiSetInternalUI(uint level, ref IntPtr owner);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint MsiInstallProductW(string packagePath, string properties);

        [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint MsiConfigureProductExW(string productCode, int installLevel, int state, string properties);
    }
}
