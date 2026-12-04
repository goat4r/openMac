using System.Globalization;
using System.Text;
using Dzmac.Core;
using Dzmac.Core.Reporting;

namespace Dzmac.Tests
{
    [TestClass]
    public class TextNetworkReportBuilderTests
    {
        [TestMethod]
        public void BuildReport_UsesNativeFieldOrderAndDotLeaders()
        {
            var entry = new NetworkReportEntry
            {
                Name = "Ethernet", Device = "Intel Adapter", DeviceManufacturer = "Intel",
                HardwareId = @"PCI\VEN_8086", ConfigId = "CFG-1", ActiveMac = "AA-BB-CC-DD-EE-FF",
                ActiveVendor = "Intel Corp", Speed = 1_000_000_000, LinkStatus = "Up, Non Operational",
                Ipv4Enabled = true, Ipv6Enabled = true, Dhcpv4Enabled = true, Dhcpv6Enabled = true,
                Ipv4Addresses = new[] { new AdapterIpv4Address("192.0.2.4", "255.255.255.0") },
                Ipv4Gateways = new (string, int?)[] { ("192.0.2.1", 25) },
                Ipv4DnsServers = new[] { "192.0.2.53", "192.0.2.54" },
                Ipv6Addresses = new[] { new AdapterIpv6Address("2001:db8::8", 64), new AdapterIpv6Address("fe80::a%5", 64) },
                Ipv6Gateways = new (string, int?)[] { ("fe80::1", 256) },
                Ipv6DnsServers = new[] { "2001:db8::53" }
            };
            var date = new DateTime(2026, 4, 8, 9, 30, 15);
            var lines = new TextNetworkReportBuilder().BuildReport(new[] { entry }, date, "1.2.3")
                .Split(new[] { "\r\n" }, StringSplitOptions.None);
            CollectionAssert.AreEqual(new[]
            {
                "OpenMAC v1.2.3", new string('=', 51), "",
                "Date: " + date.ToString("dddd, MMMM dd, yyyy  HH:mm:ss", CultureInfo.CurrentCulture),
                "", "Text Report", "===========", "", "Interface #1", "=============",
                "Connection Name.........................Ethernet",
                "Device Name.............................Intel Adapter",
                "Device Manufacturer.....................Intel",
                @"Hardware ID.............................PCI\VEN_8086",
                "Configuration ID........................CFG-1",
                "Active MAC Address......................AA-BB-CC-DD-EE-FF",
                "Active MAC Address Vendor...............Intel Corp",
                "Link Speed..............................1 gbps",
                "Link Status.............................Up, Non Operational",
                "TCP/IPv4................................True",
                "TCP/IPv6................................True",
                "DHCPv4 Enabled..........................True",
                "IPv4 Address............................192.0.2.4 (255.255.255.0)",
                "IPv4 Default Gateway....................192.0.2.1 (25)",
                "IPv4 DNS Server.........................192.0.2.53",
                "IPv4 DNS Server.........................192.0.2.54",
                "DHCPv6 Enabled..........................True",
                "IPv6 Address............................2001:0DB8:0000:0000:0000:0000:0000:0008/64",
                "IPv6 Address............................FE80:0000:0000:0000:0000:0000:0000:000A%5/64",
                "IPv6 Default Gateway....................FE80::1 (256)",
                "IPv6 DNS Server.........................2001:db8::53", "", ""
            }, lines);
        }

        [TestMethod]
        public void BuildReport_OmitsDisabledFamiliesAndKeepsAdaptersInOrder()
        {
            var first = new NetworkReportEntry { Name = "One", Dhcpv4Enabled = true, Dhcpv6Enabled = true,
                Ipv4DnsServers = new[] { "192.0.2.53" }, Ipv6DnsServers = new[] { "2001:db8::53" } };
            var second = new NetworkReportEntry { Name = "Two", Ipv6Enabled = true };
            var report = new TextNetworkReportBuilder().BuildReport(new[] { first, second }, DateTime.MinValue, "1");
            var sections = report.Split(new[] { "Interface #2" }, StringSplitOptions.None);
            Assert.AreEqual(2, sections.Length);
            Assert.IsFalse(sections[0].Contains("DHCP"));
            Assert.IsFalse(sections[0].Contains("DNS Server"));
            StringAssert.Contains(sections[1], "DHCPv6 Enabled..........................False");
            Assert.IsFalse(sections[1].Contains("DHCPv4"));
        }

        [TestMethod]
        public void BuildReport_UsesWindowsDriverOrderAndUppercaseAdapterGuid()
        {
            var ethernet = new NetworkReportEntry { Name = "Ethernet", DriverOrder = 9 };
            var debugger = new NetworkReportEntry { Name = "Kernel Debugger", DriverOrder = 1,
                ConfigId = "{2c003f53-d131-46ab-88a7-4e6646b48593}" };
            var report = new TextNetworkReportBuilder().BuildReport(new[] { ethernet, debugger }, DateTime.MinValue, "1");
            var first = report.Split(new[] { "Interface #2" }, StringSplitOptions.None)[0];
            StringAssert.Contains(first, "Connection Name.........................Kernel Debugger");
            StringAssert.Contains(first, "Configuration ID........................{2C003F53-D131-46AB-88A7-4E6646B48593}");
        }

        [TestMethod]
        public void WriteFile_UsesWindowsCodePageAndPrintTerminator()
        {
            var path = Path.GetTempFileName();
            try
            {
                const string text = "Café\r\n\r\n";
                TextNetworkReportBuilder.WriteFile(path, text);
                CollectionAssert.AreEqual(Encoding.Default.GetBytes(text + "\r\n"), File.ReadAllBytes(path));
            }
            finally { File.Delete(path); }
        }

        [DataTestMethod]
        [DataRow(1u, 0u, "Up, Non Operational")]
        [DataRow(2u, 1u, "Down, Unreachable")]
        [DataRow(1u, 2u, "Up, Disconnected")]
        [DataRow(3u, 3u, "Testing, Connecting")]
        [DataRow(1u, 4u, "Up, Connected")]
        [DataRow(1u, 5u, "Up, Operational")]
        [DataRow(0u, 6u, "Unknown, Unknown")]
        public void LinkStatusPreservesLegacyStates(uint admin, uint operational, string expected)
        {
            Assert.AreEqual(expected, TrafficCounters.FormatLinkStatus(admin, operational));
        }

        [TestMethod]
        public void SavedWindowsGatewayMetricsFollowTheAddressIndex()
        {
            var routes = ReportNetworkSettings.PairIpv4Gateways(
                new[] { "0.0.0.0", "192.0.2.1", "", "192.0.2.2" }, new[] { "12", "8" });
            Assert.AreEqual(2, routes.Count);
            Assert.AreEqual(("192.0.2.1", (int?)8), routes[0]);
            Assert.AreEqual(("192.0.2.2", (int?)0), routes[1]);
        }

        [DataTestMethod]
        [DataRow(10, 1, false)]
        [DataRow(11, 1, true)]
        [DataRow(368, 1, true)]
        [DataRow(369, 1, false)]
        [DataRow(368, 255, false)]
        public void LegacyDhcpv6ReadsOnlySuccessfulRecordSizes(int length, int flag, bool expected)
        {
            var data = new byte[length];
            if (length > 10)
                data[10] = (byte)flag;
            Assert.AreEqual(expected, ReportNetworkSettings.IsLegacyDhcpv6Enabled(data));
        }
    }
}
