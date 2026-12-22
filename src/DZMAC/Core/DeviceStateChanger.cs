using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Dzmac.Core
{
    // TMAC disables a connection with SetupDiChangeState(DICS_DISABLE, DICS_FLAG_GLOBAL). That sets
    // CONFIGFLAG_DISABLED in the device's Enum key, which Enable-NetAdapter, Device Manager and pnputil
    // all clear. Win32_NetworkAdapter.Disable uses the config-specific scope instead (CSConfigFlags),
    // which Enable-NetAdapter and TMAC's -en cannot undo.
    internal static class DeviceStateChanger
    {
        internal const uint DifPropertyChange = 0x12;
        internal const uint DicsEnable = 1;
        internal const uint DicsDisable = 2;
        internal const uint DicsFlagGlobal = 1;

        // Seam for tests: (instanceId, stateChange, scope) -> Win32 error, 0 on success.
        internal static Func<string, uint, uint, int> ChangeStateImpl = ChangeStateNative;

        public static bool TryDisableGlobal(string? instanceId, out int error)
        {
            error = 0;
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                error = -1;
                return false;
            }

            error = ChangeStateImpl(instanceId!, DicsDisable, DicsFlagGlobal);
            return error == 0;
        }

        // TMAC enables with SetupDiChangeState(DICS_ENABLE, DICS_FLAG_GLOBAL) as well. A config-specific
        // (CSConfigFlags) disable therefore survives TMAC's -en and Enable.
        public static bool TryEnableGlobal(string? instanceId, out int error)
        {
            error = 0;
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                error = -1;
                return false;
            }

            error = ChangeStateImpl(instanceId!, DicsEnable, DicsFlagGlobal);
            return error == 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpDevinfoData
        {
            public uint CbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SpPropChangeParams
        {
            public uint CbSize;
            public uint InstallFunction;
            public uint StateChange;
            public uint Scope;
            public uint HwProfile;
        }

        internal static SpPropChangeParams BuildParams(uint stateChange, uint scope) => new SpPropChangeParams
        {
            CbSize = 8, // SP_CLASSINSTALL_HEADER
            InstallFunction = DifPropertyChange,
            StateChange = stateChange,
            Scope = scope,
            HwProfile = 0
        };

        private static readonly Guid NetClass = new Guid("4d36e972-e325-11ce-bfc1-08002be10318");
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);
        private const int ErrorNoMoreItems = 259;
        private const int ErrorNotFound = 1168;

        private delegate bool DeviceAction(IntPtr set, ref SpDevinfoData data);

        private static int ChangeStateNative(string instanceId, uint stateChange, uint scope)
            => WithDevice(instanceId, (IntPtr set, ref SpDevinfoData data) =>
            {
                var parameters = BuildParams(stateChange, scope);
                return SetupDiSetClassInstallParamsW(set, ref data, ref parameters, Marshal.SizeOf(typeof(SpPropChangeParams)))
                    && SetupDiChangeState(set, ref data);
            });

        /// <summary>Uninstalls a device with DIF_REMOVE, as Device Manager does. Returns a Win32 error, 0 on success.</summary>
        internal static int RemoveDeviceNative(string instanceId)
        {
            const uint difRemove = 0x05;
            return WithDevice(instanceId, (IntPtr set, ref SpDevinfoData data) => SetupDiCallClassInstaller(difRemove, set, ref data));
        }

        // No DIGCF_PRESENT: the set also holds devices that are no longer connected.
        private static int WithDevice(string instanceId, DeviceAction action)
        {
            var classGuid = NetClass;
            var set = SetupDiGetClassDevsW(ref classGuid, IntPtr.Zero, IntPtr.Zero, 0);
            if (set == InvalidHandle)
            {
                return Marshal.GetLastWin32Error();
            }

            try
            {
                for (uint index = 0; ; index++)
                {
                    var data = new SpDevinfoData { CbSize = (uint)Marshal.SizeOf(typeof(SpDevinfoData)) };
                    if (!SetupDiEnumDeviceInfo(set, index, ref data))
                    {
                        var enumError = Marshal.GetLastWin32Error();
                        return enumError == ErrorNoMoreItems ? ErrorNotFound : enumError;
                    }

                    var buffer = new StringBuilder(512);
                    if (!SetupDiGetDeviceInstanceIdW(set, ref data, buffer, buffer.Capacity, out _)
                        || !string.Equals(buffer.ToString(), instanceId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!action(set, ref data))
                    {
                        var error = Marshal.GetLastWin32Error();
                        return error == 0 ? -1 : error;
                    }

                    return 0;
                }
            }
            finally
            {
                _ = SetupDiDestroyDeviceInfoList(set);
            }
        }

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SpDevinfoData data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SpDevinfoData data, StringBuilder buffer, int size, out int required);

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiSetClassInstallParamsW(IntPtr set, ref SpDevinfoData data, ref SpPropChangeParams parameters, int size);

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiChangeState(IntPtr set, ref SpDevinfoData data);

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiCallClassInstaller(uint function, IntPtr set, ref SpDevinfoData data);

        [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    }
}
