using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Dzmac.Core
{
    internal static class TrafficCounters
    {
        public static (uint Received, uint Sent) Read(NetworkInterface networkInterface)
        {
            var row = ReadRow(networkInterface);
            return (row.ReceivedOctets, row.SentOctets);
        }

        internal static uint ReadAdminStatus(NetworkInterface networkInterface) => ReadRow(networkInterface).AdminStatus;

        internal static string ReadLinkStatus(NetworkInterface networkInterface)
        {
            var row = ReadRow(networkInterface);
            return FormatLinkStatus(row.AdminStatus, row.OperStatus);
        }

        internal static string FormatLinkStatus(uint adminStatus, uint operStatus)
        {
            var admin = adminStatus switch { 1 => "Up", 2 => "Down", 3 => "Testing", _ => "Unknown" };
            var operational = operStatus switch
            {
                0 => "Non Operational",
                1 => "Unreachable",
                2 => "Disconnected",
                3 => "Connecting",
                4 => "Connected",
                5 => "Operational",
                _ => "Unknown"
            };
            return $"{admin}, {operational}";
        }

        private static MibIfRow ReadRow(NetworkInterface networkInterface)
        {
            if (networkInterface is KernelDebugNetworkInterface missing)
                return ReadRow(missing.Index);
            var properties = networkInterface.GetIPProperties();
            var index = networkInterface.Supports(NetworkInterfaceComponent.IPv4)
                ? properties.GetIPv4Properties()?.Index : properties.GetIPv6Properties()?.Index;
            return ReadRow((uint)(index ?? 0));
        }

        private static MibIfRow ReadRow(uint index)
        {
            var row = new MibIfRow { Index = index };
            var result = GetIfEntry(ref row);
            if (result != 0)
            {
                throw new NetworkInformationException((int)result);
            }

            return row;
        }

        // MIB_IFROW has fixed inline name, physical address, and description buffers.
        [StructLayout(LayoutKind.Explicit, Size = 860)]
        private struct MibIfRow
        {
            [FieldOffset(512)] public uint Index;
            [FieldOffset(540)] public uint AdminStatus;
            [FieldOffset(544)] public uint OperStatus;
            [FieldOffset(552)] public uint ReceivedOctets;
            [FieldOffset(576)] public uint SentOctets;
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIfEntry(ref MibIfRow row);
    }
}
