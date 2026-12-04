using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Dzmac.Core.Reporting
{
    internal class TextNetworkReportBuilder
    {
        public string BuildReport(IReadOnlyList<NetworkReportEntry> entries, DateTime generatedAt, string productVersion)
        {
            if (entries is null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var report = new StringBuilder();
            report.AppendLine($"OpenMAC v{productVersion}");
            report.AppendLine(new string('=', 51));
            report.AppendLine();
            report.AppendLine($"Date: {generatedAt.ToString("dddd, MMMM dd, yyyy  HH:mm:ss", CultureInfo.CurrentCulture)}");
            report.AppendLine();
            report.AppendLine("Text Report");
            report.AppendLine("===========");
            report.AppendLine();

            int index = 0;
            foreach (var entry in entries.OrderBy(item => item?.DriverOrder ?? int.MaxValue))
            {
                if (entry is null)
                {
                    continue;
                }

                report.AppendLine($"Interface #{++index}");
                report.AppendLine("=============");
                AppendField(report, "Connection Name", entry.Name);
                AppendField(report, "Device Name", entry.Device);
                AppendField(report, "Device Manufacturer", entry.DeviceManufacturer);
                AppendField(report, "Hardware ID", entry.HardwareId);
                var configId = Guid.TryParse(entry.ConfigId, out var id) ? id.ToString("B").ToUpperInvariant() : entry.ConfigId;
                AppendField(report, "Configuration ID", configId);
                AppendField(report, "Active MAC Address", entry.ActiveMac);
                AppendField(report, "Active MAC Address Vendor", entry.ActiveVendor);
                AppendField(report, "Link Speed", TrafficDisplay.FormatBitRate(entry.Speed));
                AppendField(report, "Link Status", entry.LinkStatus);
                AppendField(report, "TCP/IPv4", entry.Ipv4Enabled.ToString());
                AppendField(report, "TCP/IPv6", entry.Ipv6Enabled.ToString());

                if (entry.Ipv4Enabled)
                {
                    AppendField(report, "DHCPv4 Enabled", entry.Dhcpv4Enabled.ToString());
                    foreach (var address in entry.Ipv4Addresses)
                    {
                        AppendField(report, "IPv4 Address", $"{address.Address} ({address.SubnetMask})");
                    }
                    AppendRoutesAndDns(report, "IPv4", entry.Ipv4Gateways, entry.Ipv4DnsServers);
                }

                if (entry.Ipv6Enabled)
                {
                    AppendField(report, "DHCPv6 Enabled", entry.Dhcpv6Enabled.ToString());
                    foreach (var address in entry.Ipv6Addresses)
                    {
                        AppendField(report, "IPv6 Address", $"{FormatIpv6Address(address.Address)}/{address.PrefixLength}");
                    }
                    AppendRoutesAndDns(report, "IPv6", entry.Ipv6Gateways, entry.Ipv6DnsServers);
                }
                report.AppendLine();
            }

            return report.ToString();
        }

        internal static void WriteFile(string path, string report)
        {
            // VB6 Print # uses the Windows ANSI code page without a byte order mark.
            File.WriteAllBytes(path, Encoding.Default.GetBytes(report + Environment.NewLine));
        }

        private static void AppendRoutesAndDns(StringBuilder report, string family,
            IReadOnlyList<(string Address, int? Metric)> gateways, IReadOnlyList<string> dnsServers)
        {
            foreach (var gateway in gateways)
            {
                var address = family == "IPv6" ? gateway.Address.ToUpperInvariant() : gateway.Address;
                var value = gateway.Metric.HasValue ? $"{address} ({gateway.Metric})" : address;
                AppendField(report, $"{family} Default Gateway", value);
            }
            foreach (var server in dnsServers)
            {
                AppendField(report, $"{family} DNS Server", server);
            }
        }

        internal static string FormatIpv6Address(string text)
        {
            if (!IPAddress.TryParse(text, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
                return text;
            var bytes = address.GetAddressBytes();
            var groups = new string[8];
            for (var i = 0; i < groups.Length; i++)
                groups[i] = ((bytes[2 * i] << 8) | bytes[2 * i + 1]).ToString("X4", CultureInfo.InvariantCulture);
            var expanded = string.Join(":", groups);
            return address.ScopeId != 0 ? expanded + "%" + address.ScopeId.ToString(CultureInfo.InvariantCulture) : expanded;
        }

        private static void AppendField(StringBuilder report, string label, string? value)
        {
            report.Append(label.PadRight(40, '.')).AppendLine(value);
        }
    }
}
