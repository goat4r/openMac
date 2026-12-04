using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Dzmac.Core.Reporting
{
    internal static class ReportNetworkSettings
    {
        private const string Ipv6InterfaceSettings = @"SYSTEM\CurrentControlSet\Control\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\7";

        internal static string ReadHardwareId(string instance)
        {
            try
            {
                using var device = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instance}");
                return ReadStrings(device?.GetValue("HardwareID")).FirstOrDefault() ?? instance;
            }
            catch (Exception ex) when (IsRegistryUnavailable(ex))
            {
                return instance;
            }
        }

        internal static IReadOnlyDictionary<string, int> ReadDeviceOrder()
        {
            var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var netClass = new Guid("4D36E972-E325-11CE-BFC1-08002BE10318");
            const uint presentDevices = 2;
            var devices = SetupDiGetClassDevsW(ref netClass, null, IntPtr.Zero, presentDevices);
            if (devices == new IntPtr(-1))
                return order;
            try
            {
                var data = new DeviceInfoData { Size = Marshal.SizeOf<DeviceInfoData>() };
                var id = new StringBuilder(200); // MAX_DEVICE_ID_LEN includes the terminating null.
                for (int index = 0; SetupDiEnumDeviceInfo(devices, index, ref data); index++)
                {
                    if (SetupDiGetDeviceInstanceIdW(devices, ref data, id, id.Capacity, out _))
                        order[id.ToString()] = index;
                }
                return order;
            }
            finally { SetupDiDestroyDeviceInfoList(devices); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInfoData
        {
            public int Size;
            public Guid ClassGuid;
            public uint Device;
            public UIntPtr Reserved;
        }

        [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", ExactSpelling = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr devices, int index, ref DeviceInfoData data);

        [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr devices, ref DeviceInfoData data, StringBuilder id, int capacity, out int required);

        [DllImport("setupapi.dll", ExactSpelling = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);

        internal static bool ReadDhcpv4(string adapterId, bool fallback)
        {
            if (!Guid.TryParse(adapterId, out var id))
                return fallback;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{id:B}");
                return key?.GetValue("EnableDHCP") is int enabled ? enabled != 0 : fallback;
            }
            catch (Exception ex) when (IsRegistryUnavailable(ex)) { return fallback; }
        }

        internal static IReadOnlyList<string> ReadIpv6Dns(string adapterId, bool dhcpEnabled)
        {
            if (!Guid.TryParse(adapterId, out var id))
                return Array.Empty<string>();
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\{id:B}");
                var configured = key?.GetValue("NameServer") as string;
                if (string.IsNullOrWhiteSpace(configured) && dhcpEnabled)
                    configured = key?.GetValue("Dhcpv6NameServer") as string;
                return (configured ?? string.Empty).Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (Exception ex) when (IsRegistryUnavailable(ex)) { return Array.Empty<string>(); }
        }

        private static bool IsRegistryUnavailable(Exception error) =>
            error is System.Security.SecurityException || error is UnauthorizedAccessException || error is System.IO.IOException;

        internal static IReadOnlyList<AdapterIpv6Address> ReadIpv6Addresses(string adapterId, IReadOnlyList<AdapterIpv6Address> fallback)
        {
            const ushort afInet6 = 23;
            if (!Guid.TryParse(adapterId, out var guid) || ConvertInterfaceGuidToLuid(ref guid, out var luid) != 0
                || GetUnicastIpAddressTable(afInet6, out var table) != 0)
                return fallback;
            try
            {
                var result = new List<AdapterIpv6Address>();
                var count = Marshal.ReadInt32(table);
                // Native MIB_UNICASTIPADDRESS_TABLE has 8-byte alignment and fixed 80-byte rows on Windows.
                for (var i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(table, checked(8 + i * 80));
                    if (unchecked((ulong)Marshal.ReadInt64(row, 32)) != luid || Marshal.ReadInt16(row) != afInet6)
                        continue;
                    var bytes = new byte[16];
                    Marshal.Copy(IntPtr.Add(row, 8), bytes, 0, bytes.Length);
                    var address = new IPAddress(bytes);
                    if (address.IsIPv6LinkLocal)
                        address.ScopeId = unchecked((uint)Marshal.ReadInt32(row, 40));
                    result.Add(new AdapterIpv6Address(address.ToString(), Marshal.ReadByte(row, 60)));
                }
                return result;
            }
            finally { FreeMibTable(table); }
        }

        internal static bool ReadDhcpv6(string adapterId)
        {
            if (!Guid.TryParse(adapterId, out var guid) || ConvertInterfaceGuidToLuid(ref guid, out var luid) != 0)
                return false;

            var name = BitConverter.ToString(BitConverter.GetBytes(luid)).Replace("-", "");
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(Ipv6InterfaceSettings);
                return IsLegacyDhcpv6Enabled(key?.GetValue(name) as byte[]);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                return false;
            }
        }

        // TMAC reads offset 10 after a successful query into a 368-byte buffer.
        internal static bool IsLegacyDhcpv6Enabled(byte[]? record) =>
            record is { Length: > 10 and <= 368 } && record[10] == 1;

        internal static IReadOnlyList<(string Address, int? Metric)> ReadGateways(string adapterId,
            IReadOnlyList<string> fallback, bool ipv6, bool enabled)
        {
            if (enabled && Guid.TryParse(adapterId, out var guid)
                && ConvertInterfaceGuidToLuid(ref guid, out var luid) == 0 && ConvertInterfaceLuidToIndex(ref luid, out var index) == 0)
            {
                try
                {
                    return ipv6 ? ReadIpv6Gateways(index) : ReadIpv4Gateways(index);
                }
                catch (Win32Exception ex)
                {
                    Diagnostics.Warning("report_route_metrics_unavailable", ex.Message);
                }
            }
            if (!ipv6 && Guid.TryParse(adapterId, out var interfaceGuid))
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{interfaceGuid:B}");
                    if (key != null)
                    {
                        var prefix = key.GetValue("EnableDHCP") is int dhcp && dhcp != 0 ? "Dhcp" : "";
                        var stored = ReadStrings(key.GetValue(prefix + "DefaultGateway"));
                        var metrics = ReadStrings(key.GetValue(prefix + "DefaultGatewayMetric"));
                        if (stored.Length > 0)
                            return PairIpv4Gateways(stored, metrics);
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
                {
                    Diagnostics.Warning("report_saved_gateways_unavailable", ex.Message);
                }
            }
            return fallback.Select(address => (address, (int?)null)).ToArray();
        }

        private static string[] ReadStrings(object? value) =>
            value is string[] values ? values : value is string text ? new[] { text } : Array.Empty<string>();

        internal static IReadOnlyList<(string Address, int? Metric)> PairIpv4Gateways(string[] addresses, string[] metrics)
        {
            var result = new List<(string Address, int? Metric)>();
            for (var i = 0; i < addresses.Length; i++)
            {
                if (!IPAddress.TryParse(addresses[i], out var address)
                    || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || address.Equals(IPAddress.Any))
                    continue;
                int metric = 0;
                if (i < metrics.Length)
                    int.TryParse(metrics[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out metric);
                result.Add((address.ToString(), Math.Max(0, metric)));
            }
            return result;
        }

        private static List<(string Address, int? Metric)> ReadIpv4Gateways(uint index)
        {
            var result = new List<(string Address, int? Metric)>();
            uint size = 0;
            var status = GetIpForwardTable(null, ref size, false);
            // MIB_IPFORWARDTABLE starts with a DWORD count followed by 56-byte MIB_IPFORWARDROWs.
            for (var attempt = 0; status == 122 && attempt < 3; attempt++)
            {
                var table = new byte[checked((int)size)];
                status = GetIpForwardTable(table, ref size, false);
                if (status != 0)
                    continue;
                var count = BitConverter.ToUInt32(table, 0);
                if (count > (table.Length - 4) / 56)
                    throw new Win32Exception(13);
                for (var row = 4; row < 4 + count * 56; row += 56)
                {
                    if (BitConverter.ToUInt32(table, row) != 0 || BitConverter.ToUInt32(table, row + 4) != 0
                        || BitConverter.ToUInt32(table, row + 16) != index)
                        continue;
                    var hop = new IPAddress(BitConverter.ToUInt32(table, row + 12));
                    var metric = Math.Max(0, BitConverter.ToInt32(table, row + 36));
                    result.Add((hop.ToString(), metric));
                }
            }
            if (status != 0)
                throw new Win32Exception((int)status);
            return result;
        }

        private static List<(string Address, int? Metric)> ReadIpv6Gateways(uint index)
        {
            const ushort afInet6 = 23;
            var result = new List<(string Address, int? Metric)>();
            var seen = new HashSet<IPAddress>();
            var status = GetIpForwardTable2(afInet6, out var table);
            if (status != 0)
                throw new Win32Exception((int)status);
            try
            {
                var count = Marshal.ReadInt32(table);
                // The aligned ROW2 array begins at offset 8. Each 104-byte row contains
                // InterfaceIndex at 8, NextHop at 44 and the independent route Metric at 84.
                for (var i = 0; i < count; i++)
                {
                    var row = IntPtr.Add(table, checked(8 + 104 * i));
                    if (Marshal.ReadInt32(row, 8) != index || Marshal.ReadInt16(row, 44) != afInet6)
                        continue;
                    var bytes = new byte[16];
                    Marshal.Copy(IntPtr.Add(row, 52), bytes, 0, bytes.Length);
                    var hop = new IPAddress(bytes);
                    if (!hop.Equals(IPAddress.IPv6Any) && seen.Add(hop))
                        result.Add((hop.ToString(), Marshal.ReadInt32(row, 84)));
                }
                return result;
            }
            finally
            {
                FreeMibTable(table);
            }
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint ConvertInterfaceGuidToLuid(ref Guid guid, out ulong luid);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint ConvertInterfaceLuidToIndex(ref ulong luid, out uint index);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIpForwardTable([Out] byte[]? table, ref uint size, bool order);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetUnicastIpAddressTable(ushort family, out IntPtr table);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIpForwardTable2(ushort family, out IntPtr table);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern void FreeMibTable(IntPtr table);
    }
}
