using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace Dzmac.Core.Automation
{
    /// <summary>Finds out which network an adapter is on: the Wi-Fi network name and the router's hardware address.</summary>
    internal static class NetworkIdentityReader
    {
        private const int WlanOpcodeCurrentConnection = 7;
        private const int WlanInterfaceStateConnected = 1;
        private const int SsidLengthOffset = 520;
        private const int SsidBytesOffset = 524;

        /// <summary>The name of the Wi-Fi network the adapter is connected to, or null when it is not connected or has no WLAN service.</summary>
        public static string? CurrentSsid(Guid interfaceGuid)
        {
            var handle = IntPtr.Zero;
            try
            {
                if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0)
                {
                    return null;
                }

                var guid = interfaceGuid;
                if (WlanQueryInterface(handle, ref guid, WlanOpcodeCurrentConnection, IntPtr.Zero, out var size, out var data, IntPtr.Zero) != 0
                    || data == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    // WLAN_CONNECTION_ATTRIBUTES: state(4) mode(4) profile name(512) then the association's SSID: length(4) bytes(32).
                    if (size < SsidBytesOffset + 32 || Marshal.ReadInt32(data, 0) != WlanInterfaceStateConnected)
                    {
                        return null;
                    }

                    var length = Marshal.ReadInt32(data, SsidLengthOffset);
                    if (length <= 0 || length > 32)
                    {
                        return null;
                    }

                    var bytes = new byte[length];
                    Marshal.Copy(IntPtr.Add(data, SsidBytesOffset), bytes, 0, length);
                    return Encoding.UTF8.GetString(bytes);
                }
                finally
                {
                    WlanFreeMemory(data);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is SEHException)
            {
                Diagnostics.Debug("wlan_api_unavailable", ("detail", ex.Message));
                return null;
            }
            finally
            {
                if (handle != IntPtr.Zero)
                {
                    _ = WlanCloseHandle(handle, IntPtr.Zero);
                }
            }
        }

        /// <summary>
        ///     The hardware address that identifies the wired network: the IPv4 default gateway's, or on a network
        ///     without one (a local-only network) the DHCP server's. Asked with ARP; dashed and upper case, or null.
        /// </summary>
        public static string? GatewayMac(NetworkInterface adapter, out IPAddress? gateway)
        {
            gateway = null;
            try
            {
                var properties = adapter.GetIPProperties();
                gateway = properties.GatewayAddresses.Select(g => g.Address).FirstOrDefault(IsUsableIpv4)
                    ?? properties.DhcpServerAddresses.FirstOrDefault(IsUsableIpv4);
                return gateway is null ? null : ResolveMac(gateway);
            }
            catch (NetworkInformationException ex)
            {
                Diagnostics.Debug("gateway_read_failed", ("detail", ex.Message));
                return null;
            }
        }

        private static bool IsUsableIpv4(IPAddress address)
            => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !address.Equals(IPAddress.Any)
               && !address.Equals(IPAddress.Broadcast) && !IPAddress.IsLoopback(address);

        internal static string? ResolveMac(IPAddress address)
        {
            var destination = BitConverter.ToUInt32(address.GetAddressBytes(), 0);
            var mac = new byte[6];
            var length = mac.Length;
            if (SendARP(destination, 0, mac, ref length) != 0 || length != 6)
            {
                return null;
            }

            return BitConverter.ToString(mac).ToUpperInvariant();
        }

        [DllImport("wlanapi.dll")]
        private static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        private static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved,
            out int dataSize, out IntPtr data, IntPtr opcodeValueType);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(uint destinationIp, uint sourceIp, byte[] macAddress, ref int physicalAddressLength);
    }
}
