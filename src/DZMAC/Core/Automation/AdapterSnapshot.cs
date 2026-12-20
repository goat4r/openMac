using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Dzmac.Core.Automation
{
    internal static class AdapterSnapshot
    {
        internal static AdapterObservation Observe(NetworkInterface nic, MacAddress? live, bool needsSsid, bool needsGateway)
        {
            var up = nic.OperationalStatus == OperationalStatus.Up;
            var ssid = up && needsSsid && nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && Guid.TryParse(nic.Id, out var id)
                ? NetworkIdentityReader.CurrentSsid(id) : null;
            return new AdapterObservation
            {
                Id = nic.Id,
                Kind = AdapterCapabilities.Classify(new AdapterCapabilities.ProbeInput
                {
                    Description = nic.Description, IfType = (int)nic.NetworkInterfaceType
                }),
                Connected = up,
                Live = live,
                Identity = new NetworkIdentity(ssid, up && needsGateway ? CachedGateway(nic) : null)
            };
        }

        // NetworkIdentityReader.GatewayMac sends an ARP request. Refreshing the list must be passive.
        private static string? CachedGateway(NetworkInterface nic)
        {
            try
            {
                var properties = nic.GetIPProperties();
                var gateway = properties.GatewayAddresses.Select(g => g.Address).FirstOrDefault(Usable)
                    ?? properties.DhcpServerAddresses.FirstOrDefault(Usable);
                if (gateway == null || properties.GetIPv4Properties() is not { } ipv4) return null;

                var size = 0;
                if (GetIpNetTable(null, ref size, false) != 122 || size < 4) return null;
                var table = new byte[size];
                return GetIpNetTable(table, ref size, false) == 0 ? FindGateway(table, ipv4.Index, gateway) : null;
            }
            catch (NetworkInformationException) { return null; }
        }

        private static bool Usable(IPAddress address)
            => address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any)
                && !address.Equals(IPAddress.Broadcast) && !IPAddress.IsLoopback(address);

        internal static string? FindGateway(byte[] table, int index, IPAddress gateway)
        {
            // MIB_IPNETTABLE starts with a count, then 24-byte MIB_IPNETROW records.
            if (table.Length < 4) return null;
            var count = Math.Min(BitConverter.ToInt32(table, 0), (table.Length - 4) / 24);
            var address = BitConverter.ToInt32(gateway.GetAddressBytes(), 0);
            for (var i = 0; i < count; i++)
            {
                var offset = 4 + i * 24;
                if (BitConverter.ToInt32(table, offset) == index && BitConverter.ToInt32(table, offset + 4) == 6 &&
                    BitConverter.ToInt32(table, offset + 16) == address && BitConverter.ToInt32(table, offset + 20) is 3 or 4)
                    return BitConverter.ToString(table, offset + 8, 6);
            }
            return null;
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int GetIpNetTable([Out] byte[]? table, ref int size, bool order);
    }
}
