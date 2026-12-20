using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Dzmac.Core.Automation;
using Dzmac.Core.Reporting;

namespace Dzmac.Core.Presets
{
    internal sealed class PresetApplyPlan
    {
        internal PresetApplyPlan(TpfPreset preset, Func<TpfPreset, string> createMac, bool restart, bool allowPrefixRetry, bool protect)
        {
            Network = NetworkPresetSettings.FromPreset(preset, TpfMacMode.Excluded, allowEmpty: true);
            Mode = preset.MacMode;
            if (Mode != TpfMacMode.Excluded)
            {
                var mac = createMac(preset);
                if (mac.Length != 0) Target = new MacAddress(mac);
            }
            Options = new MacChangeOptions { Restart = restart, AllowPrefixRetry = allowPrefixRetry, Source = "preset", Action = "preset" };
            CheckSeconds = protect ? 30 : 0;
        }

        internal NetworkPresetSettings Network { get; }
        internal TpfMacMode Mode { get; }
        internal MacAddress? Target { get; }
        internal MacChangeOptions Options { get; }
        internal int CheckSeconds { get; }

        internal (bool Applied, string? Note) Execute(Func<MacOperationResult> applyMac,
            Func<WifiRetryPlan, MacOperationResult?> retry, Action applyNetwork)
        {
            string? note = null;
            if (Mode != TpfMacMode.Excluded)
            {
                var result = applyMac();
                if (Target is not null && WifiRetryPlan.Create(result) is { } offer)
                {
                    result = retry(offer);
                    if (result is null) return (false, null);
                }

                if (result.Code == MacResultCodes.StillChanged)
                    note = result.Message;
                else if (!result.Success)
                    throw new AppException(result.Message);
                else
                    note = result.Note;
            }

            applyNetwork();
            return (true, note);
        }
    }

    internal sealed class PresetPreviewRow
    {
        internal PresetPreviewRow(string setting, string now, string after)
        {
            Setting = setting;
            Now = now;
            After = after;
        }

        internal string Setting { get; }
        internal string Now { get; }
        internal string After { get; }
        internal bool Changed => Now != After;
    }

    internal sealed class PresetPreview
    {
        internal PresetPreview(IReadOnlyList<PresetPreviewRow> rows) => Rows = rows;
        internal IReadOnlyList<PresetPreviewRow> Rows { get; }
        internal bool HasChanges => Rows.Any(row => row.Changed);
        internal string Summary => HasChanges ? "Highlighted settings will change." : "Nothing will change.";
    }

    internal sealed class PresetSnapshot
    {
        internal NetworkReportEntry Current { get; set; } = new NetworkReportEntry();
        internal string OriginalMac { get; set; } = string.Empty;
        internal MacAddress? StoredMac { get; set; }
        internal WindowsProxySettings.Snapshot? Proxy { get; set; }
        internal bool AutomaticDns4 { get; set; }
        internal bool AutomaticDns6 { get; set; }
        internal int Ipv6Index { get; set; }
    }

    internal static class PresetPreviewBuilder
    {
        private const string Automatic = "Automatic";
        private const string Dhcp = "Automatic (DHCP)";

        internal static PresetPreview Build(PresetApplyPlan plan, PresetSnapshot snapshot)
        {
            var rows = new List<PresetPreviewRow>();
            if (plan.Mode != TpfMacMode.Excluded)
                AddMac(rows, plan, snapshot);
            if (plan.Network.Ipv4 is { } ipv4)
                AddIpv4(rows, ipv4, snapshot.Current, snapshot.AutomaticDns4);
            if (plan.Network.Ipv6 is { } ipv6)
                AddIpv6(rows, ipv6, snapshot.Current, snapshot.AutomaticDns6, snapshot.Ipv6Index);
            if (plan.Network.Proxy is { } requested)
            {
                var now = snapshot.Proxy ?? throw new InvalidOperationException("The current Windows proxy setting is unavailable.");
                var after = WindowsProxySettings.PrepareChange(now, requested.Enabled, plan.Network.ProxyEndpoint);
                rows.Add(new PresetPreviewRow("Windows proxy", Proxy(now), Proxy(after)));
            }
            return new PresetPreview(rows);
        }

        private static void AddMac(List<PresetPreviewRow> rows, PresetApplyPlan plan, PresetSnapshot snapshot)
        {
            var restart = plan.Options.Restart;
            var saved = snapshot.StoredMac?.ToString(MacAddress.MacDelimiter.Dash);
            var now = saved ?? snapshot.OriginalMac;
            var label = plan.Mode switch
            {
                TpfMacMode.Random => "Random MAC address",
                TpfMacMode.RandomWith02 => "Random MAC (02)",
                _ => plan.Target is null ? "Original MAC address" : "Custom MAC address"
            };
            if (!restart) label += " on restart";
            if (restart && snapshot.Current.ActiveMac != now) now = snapshot.Current.ActiveMac + " (saved " + now + ")";

            var after = snapshot.OriginalMac;
            if (plan.Target is { } target)
            {
                var hex = target.ToString();
                var prefixes = MacRotationService.AttemptPrefixes(hex.Substring(0, 2), restart && plan.Options.AllowPrefixRetry);
                var attempts = prefixes.Select(prefix => new MacAddress(prefix + hex.Substring(2)).ToString(MacAddress.MacDelimiter.Dash));
                after = string.Join(" then ", attempts);
            }
            // Storing the factory address as an override and removing an override have different effects.
            if (saved is not null) now += " (override)";
            if (plan.Target is not null) after += " (override)";
            rows.Add(new PresetPreviewRow(label, now, after));
        }

        private static void AddIpv4(List<PresetPreviewRow> rows, TpfNativeIpv4Settings ipv4, NetworkReportEntry current, bool automaticDns)
        {
            var addresses = NetworkPresetSettings.StaticAddresses(ipv4);
            var gateways = NetworkPresetSettings.StaticGateways(ipv4);
            var dhcp = current.Dhcpv4Enabled;
            if (ipv4.UseDhcp || addresses is not null)
            {
                rows.Add(new PresetPreviewRow("IPv4 mode", dhcp ? Dhcp : "Static", ipv4.UseDhcp ? Dhcp : "Static"));
                var ip = Join(current.Ipv4Addresses.Select(item => item.Address));
                var mask = Join(current.Ipv4Addresses.Select(item => item.SubnetMask));
                rows.Add(new PresetPreviewRow("IPv4 address", ip, addresses is null ? (dhcp ? ip : Dhcp) : Join(addresses.Select(item => item.Address))));
                rows.Add(new PresetPreviewRow("Subnet mask", mask, addresses is null ? (dhcp ? mask : Dhcp) : Join(addresses.Select(item => item.Mask))));
            }
            if (ipv4.UseDhcp || gateways is not null)
            {
                var now = Join(current.Ipv4Gateways.Select(g => Gateway(g.Address, g.Metric)));
                var metrics = gateways?.Any(g => g.Metric > 0) == true;
                var after = gateways is null ? (dhcp ? now : Dhcp) :
                    Join(gateways.Select(g => Gateway(g.Address, metrics ? Math.Max(1, g.Metric) : 0)));
                rows.Add(new PresetPreviewRow("IPv4 gateway", now, after));
            }
            // EnableDHCP clears the DNS search order before an optional explicit DNS list is installed.
            if (ipv4.UseDhcp || ipv4.Dns is not null)
                rows.Add(new PresetPreviewRow("IPv4 DNS", Dns(current.Ipv4DnsServers, automaticDns),
                    ipv4.Dns is { Length: > 0 } servers ? Join(servers) : Automatic));
        }

        private static void AddIpv6(List<PresetPreviewRow> rows, TpfIpv6Settings ipv6, NetworkReportEntry current, bool automaticDns, int index)
        {
            var addresses = current.Ipv6Addresses.Select(a => new TpfIpv6Entry(IPAddress.Parse(a.Address), a.PrefixLength)).ToArray();
            var gateways = current.Ipv6Gateways.Select(g => new TpfIpv6Entry(IPAddress.Parse(g.Address), g.Metric ?? -1)).ToArray();
            var plan = Ipv6PresetPlan.Prepare(current.ConfigId!, index, ipv6, addresses, gateways);
            if (ipv6.UseDhcp)
                rows.Add(new PresetPreviewRow("IPv6 mode", current.Dhcpv6Enabled ? Dhcp : "Router discovery", Dhcp));
            else
            {
                // Manual IPv6 entries are additive. The planner validates conflicts and ignores duplicates.
                if (ipv6.Addresses is { Length: > 0 } added)
                    AddEntries(rows, "IPv6 addresses", addresses, added, a => $"{Unscoped(a.Address)}/{a.Value}");
                if (ipv6.Gateways is { Length: > 0 } routes)
                    AddEntries(rows, "IPv6 gateway", gateways, routes, g => Gateway(Unscoped(g.Address), g.Value));
            }

            if (ipv6.Dns is not null)
            {
                var after = plan.DnsServers?.Replace(",", Environment.NewLine) ?? (ipv6.UseDhcp ? Automatic : "None");
                rows.Add(new PresetPreviewRow("IPv6 DNS", Dns(current.Ipv6DnsServers, automaticDns), after));
            }
        }

        private static void AddEntries(List<PresetPreviewRow> rows, string setting, TpfIpv6Entry[] current,
            TpfIpv6Entry[] added, Func<TpfIpv6Entry, string> format)
        {
            var now = current.Select(format).Distinct().ToArray();
            rows.Add(new PresetPreviewRow(setting, Join(now), Join(now.Union(added.Select(format)))));
        }

        private static string Unscoped(IPAddress address) => new IPAddress(address.GetAddressBytes()).ToString();
        private static string Join(IEnumerable<string> values) => string.Join(Environment.NewLine, values.DefaultIfEmpty("None"));
        private static string Dns(IEnumerable<string> servers, bool automatic) => automatic ? Automatic :
            Join(servers.Select(s => IPAddress.TryParse(s, out var address) ? address.ToString() : s));
        private static string Gateway(string address, int? metric) => metric switch
        {
            null or < 0 => address,
            0 => address + " (default metric)",
            _ => $"{address} (metric {metric})"
        };
        private static string Proxy(WindowsProxySettings.Snapshot snapshot) => snapshot.Enabled ? snapshot.Server : "Off";
    }
}
