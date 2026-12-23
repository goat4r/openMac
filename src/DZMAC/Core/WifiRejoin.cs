using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Dzmac.Core
{
    /// <summary>The Wi-Fi state of one interface (replaceable in tests).</summary>
    internal interface IWifiLink
    {
        /// <summary>The saved profile in use, or null when the interface is not connected or is not Wi-Fi.</summary>
        string? CurrentProfile();

        /// <summary>WLAN_INTERFACE_STATE, or null while Windows does not list the interface.</summary>
        int? State();

        bool Connect(string profile);
    }

    /// <summary>
    ///     Restarting a Wi-Fi adapter drops its network. Windows rejoins only profiles set to connect automatically, so
    ///     a network the user joined by hand stayed offline after an address change. This rejoins the same profile.
    /// </summary>
    internal static class WifiRejoin
    {
        internal const int Disconnected = 4;
        private const int PollMs = 250;
        private const int GraceMs = 2000;
        private const int TimeoutMs = 10000;

        /// <summary>Returns true when the interface is connecting or connected again. Best effort: never throws.</summary>
        internal static bool Run(IWifiLink link, string profile, Action<int>? sleep = null)
        {
            sleep ??= Thread.Sleep;
            var idle = 0;
            for (var waited = 0; waited < TimeoutMs; waited += PollMs)
            {
                var state = link.State();
                // Connected, associating, discovering or authenticating: Windows is already on it.
                if (state is 1 or 5 or 6 or 7) return true;
                // Give an automatic profile a moment before asking for it.
                idle = state == Disconnected ? idle + PollMs : 0;
                if (idle > GraceMs)
                {
                    var asked = link.Connect(profile);
                    if (asked) Diagnostics.Info("wifi_rejoin_requested");
                    else Diagnostics.Warning("wifi_rejoin_failed", "Windows did not accept the request to rejoin the Wi-Fi network.");
                    return asked;
                }

                sleep(PollMs);
            }

            Diagnostics.Warning("wifi_rejoin_failed", "The Wi-Fi interface was not ready in time to rejoin its network.");
            return false;
        }
    }

    internal sealed class WindowsWifiLink : IWifiLink
    {
        private const int OpcodeInterfaceState = 6;
        private const int OpcodeCurrentConnection = 7;
        private const int ProfileNameOffset = 8;
        private readonly Guid _interface;

        public WindowsWifiLink(Guid interfaceGuid) => _interface = interfaceGuid;

        public string? CurrentProfile() => Query(OpcodeCurrentConnection, (data, size) =>
        {
            // WLAN_CONNECTION_ATTRIBUTES: state(4) mode(4) profile name(256 characters).
            if (size < ProfileNameOffset + 512 || Marshal.ReadInt32(data) != 1) return null;
            var name = Marshal.PtrToStringUni(IntPtr.Add(data, ProfileNameOffset));
            return string.IsNullOrEmpty(name) ? null : name;
        });

        public int? State() => int.TryParse(Query(OpcodeInterfaceState,
            (data, size) => size < 4 ? null : Marshal.ReadInt32(data).ToString()), out var state) ? state : null;

        public bool Connect(string profile) => WithClient(handle =>
        {
            var guid = _interface;
            var request = new ConnectionParameters { Profile = profile, BssType = 1 /* infrastructure */ };
            var error = WlanConnect(handle, ref guid, ref request, IntPtr.Zero);
            if (error != 0) Diagnostics.Debug("wifi_connect_failed", ("error", error));
            return error == 0;
        });

        private string? Query(int opcode, Func<IntPtr, int, string?> read) => WithClient(handle =>
        {
            var guid = _interface;
            if (WlanQueryInterface(handle, ref guid, opcode, IntPtr.Zero, out var size, out var data, IntPtr.Zero) != 0 || data == IntPtr.Zero)
                return null;
            try { return read(data, size); }
            finally { WlanFreeMemory(data); }
        });

        private static T? WithClient<T>(Func<IntPtr, T?> action)
        {
            var handle = IntPtr.Zero;
            try
            {
                return WlanOpenHandle(2, IntPtr.Zero, out _, out handle) == 0 ? action(handle) : default;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is SEHException)
            {
                Diagnostics.Debug("wlan_api_unavailable", ("detail", ex.Message));
                return default;
            }
            finally
            {
                if (handle != IntPtr.Zero) _ = WlanCloseHandle(handle, IntPtr.Zero);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnectionParameters
        {
            public int Mode; // 0: saved profile
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid;
            public IntPtr DesiredBssids;
            public int BssType;
            public uint Flags;
        }

        [DllImport("wlanapi.dll")]
        private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        private static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved,
            out int dataSize, out IntPtr data, IntPtr opcodeValueType);

        [DllImport("wlanapi.dll")]
        private static extern int WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid, ref ConnectionParameters parameters, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);
    }
}
