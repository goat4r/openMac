using System;
using System.Collections.Generic;

namespace Dzmac.Core.Reporting
{
    internal sealed class NetworkReportEntry
    {
        public string? Name { get; set; }
        public string? Device { get; set; }
        public string? DeviceManufacturer { get; set; }
        public string? HardwareId { get; set; }
        public int DriverOrder { get; set; } = int.MaxValue;
        public string? ConfigId { get; set; }
        public string? ActiveMac { get; set; }
        public string? ActiveVendor { get; set; }
        public long Speed { get; set; }
        public string? LinkStatus { get; set; }
        public bool Ipv4Enabled { get; set; }
        public bool Ipv6Enabled { get; set; }
        public bool Dhcpv4Enabled { get; set; }
        public bool Dhcpv6Enabled { get; set; }
        public IReadOnlyList<AdapterIpv4Address> Ipv4Addresses { get; set; } = Array.Empty<AdapterIpv4Address>();
        public IReadOnlyList<AdapterIpv6Address> Ipv6Addresses { get; set; } = Array.Empty<AdapterIpv6Address>();
        public IReadOnlyList<(string Address, int? Metric)> Ipv4Gateways { get; set; } = Array.Empty<(string, int?)>();
        public IReadOnlyList<(string Address, int? Metric)> Ipv6Gateways { get; set; } = Array.Empty<(string, int?)>();
        public IReadOnlyList<string> Ipv4DnsServers { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> Ipv6DnsServers { get; set; } = Array.Empty<string>();
    }
}
