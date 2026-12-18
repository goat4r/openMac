using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Cli.Commands
{
    internal static class PresetEditor
    {
        private static readonly string[] Fields = { "ip4", "gw4", "dns4", "ip6", "gw6", "dns6", "proxy", "address-mode" };

        internal static bool HasFields(CommandArgs args) => Fields.Any(args.Has);

        internal static TpfFile Edit(TpfFile file, string name, bool create, CommandArgs args)
        {
            if (!HasFields(args)) throw new UsageException("Supply at least one preset field.");
            if (name.Trim().Length == 0 || name.Any(char.IsControl) || name.Length > 128)
                throw new UsageException("Choose a preset name with 1 to 128 printable characters.");
            if (file.ParseWarnings.Count != 0 || TpfSerializer.WouldDiscardSourceData(file))
                throw new InvalidDataException("This preset file cannot be safely edited.");
            var matches = file.Presets.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != (create ? 0 : 1))
                throw new UsageException(create ? "A preset with this name already exists." : "Expected one matching preset.");
            var preset = create ? new TpfPreset { Name = name } : matches[0];
            if (create) file.Presets.Add(preset);

            var native = preset.NativeRecord;
            if (args.Has("address-mode"))
            {
                preset.MacMode = args.Get("address-mode")?.ToLowerInvariant() switch
                {
                    "original" => TpfMacMode.Original, "exclude" => TpfMacMode.Excluded,
                    _ => throw new UsageException("Choose original or exclude for --address-mode.")
                };
                preset.CustomMac = "";
            }
            if (args.Has("ip4") || args.Has("gw4") || args.Has("dns4"))
            {
                var v4 = native != null ? TmacTpfLayout.ReadIpv4(native)
                    : preset.EditedNativeIpv4 ?? NetworkPresetSettings.FromCompactIpv4(preset.Ipv4) ?? new TpfNativeIpv4Settings();
                Family(args, "4", v4, null);
                preset.EditedNativeIpv4 = v4;
            }
            if (args.Has("ip6") || args.Has("gw6") || args.Has("dns6"))
            {
                var v6 = native != null ? TmacTpfLayout.ReadIpv6(native) : preset.EditedIpv6 ?? new TpfIpv6Settings();
                Family(args, "6", null, v6);
                preset.EditedIpv6 = v6;
            }
            if (args.Get("proxy") is string proxy)
            {
                var value = new TpfProxySettings { Included = !proxy.Equals("exclude", StringComparison.OrdinalIgnoreCase) };
                if (value.Included && !proxy.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    try { WindowsProxySettings.PrepareChange(new WindowsProxySettings.Snapshot(0, ""), true, proxy); }
                    catch (InvalidDataException ex) { throw new UsageException(ex.Message); }
                    proxy = proxy.Trim();
                    var colon = proxy.LastIndexOf(':');
                    value.Enabled = true;
                    value.Server = proxy.Substring(0, colon).Trim('[', ']');
                    value.Port = int.Parse(proxy.Substring(colon + 1), CultureInfo.InvariantCulture);
                }
                preset.EditedProxy = value;
            }

            // Validate the serialized result, including native records retained from older files.
            var rewritten = TpfSerializer.CreateNativeFile(file.Presets);
            var saved = rewritten.Presets.Single(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            _ = NetworkPresetSettings.FromPreset(saved, saved.MacMode);
            return rewritten;
        }

        private static void Family(CommandArgs args, string family, TpfNativeIpv4Settings? four, TpfIpv6Settings? six)
        {
            var ip = args.Get("ip" + family);
            var gw = args.Get("gw" + family);
            var dns = args.Get("dns" + family);
            var mode = ip?.ToLowerInvariant();
            var useDhcp = mode == "dhcp" || (ip == null && (four?.UseDhcp ?? six!.UseDhcp));
            if (mode == "exclude" && (gw != null || dns != null))
                throw new UsageException("An excluded IP family cannot have gateway or DNS edits.");
            if (useDhcp && gw != null && !gw.Equals("exclude", StringComparison.OrdinalIgnoreCase))
                throw new UsageException("Manual gateways require static addressing.");
            if (four != null)
            {
                four.Included = mode != "exclude";
                four.UseDhcp = useDhcp;
                if (mode is "dhcp" or "exclude") { four.Addresses = null; four.Gateways = null; }
                else if (ip != null) four.Addresses = Entries(ip, false, true).Select(e => (e.Address.ToString(), Mask(e.Value))).ToArray();
                if (gw != null) four.Gateways = gw.Equals("exclude", StringComparison.OrdinalIgnoreCase) ? null :
                    Entries(gw, false, false).Select(e => (e.Address.ToString(), e.Value)).ToArray();
                if (mode == "exclude") four.Dns = null;
                else if (dns != null) four.Dns = Dns(dns, false);
            }
            else if (six != null)
            {
                six.Included = mode != "exclude";
                six.UseDhcp = useDhcp;
                if (mode is "dhcp" or "exclude") { six.Addresses = null; six.Gateways = null; }
                else if (ip != null) six.Addresses = Entries(ip, true, true);
                if (gw != null) six.Gateways = gw.Equals("exclude", StringComparison.OrdinalIgnoreCase) ? null : Entries(gw, true, false);
                if (mode == "exclude") six.Dns = null;
                else if (dns != null) six.Dns = Dns(dns, true);
            }
        }

        private static string Mask(int prefix) => string.Join(".", Enumerable.Range(0, 4)
            .Select(i => (255 << (8 - Math.Max(0, Math.Min(8, prefix - 8 * i)))) & 255));

        internal static IPAddress ParseIp(string text, bool ipv6)
        {
            if ((!ipv6 && !IpAddressValidator.TryValidateIpv4Address(text, out _))
                || !IPAddress.TryParse(text, out var ip) || ip.AddressFamily != (ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork)
                || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)
                || (ipv6 ? ip.ScopeId != 0 || ip.IsIPv4MappedToIPv6 || ip.IsIPv6Multicast : ip.GetAddressBytes()[0] >= 224 || ip.GetAddressBytes()[0] == 0))
                throw new UsageException($"Invalid IPv{(ipv6 ? 6 : 4)} address '{text}'.");
            return ip;
        }

        private static string[]? Dns(string value, bool ipv6)
        {
            if (value.Equals("exclude", StringComparison.OrdinalIgnoreCase)) return null;
            if (value.Equals("clear", StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();
            var addresses = value.Split(',').Select(s => ParseIp(s.Trim(), ipv6).ToString()).ToArray();
            if (addresses.Distinct().Count() != addresses.Length) throw new UsageException("Duplicate DNS server.");
            return addresses;
        }

        internal static TpfIpv6Entry[] Entries(string value, bool ipv6, bool address)
        {
            var items = new List<TpfIpv6Entry>();
            var seen = new HashSet<IPAddress>();
            foreach (var entry in value.Split(','))
            {
                var parts = entry.Trim().Split('/');
                if (parts.Length != 2) throw new UsageException(address ? "Use address/prefix or IPv4 address/mask." : "Use gateway/metric.");
                var ip = ParseIp(parts[0], ipv6);
                if (!seen.Add(ip)) throw new UsageException("Duplicate network entry.");
                int number;
                if (address && !ipv6 && IpAddressValidator.TryValidateIpv4SubnetMask(parts[1], out var mask))
                    number = IPAddress.Parse(mask).GetAddressBytes().Sum(b => Convert.ToString(b, 2).Count(bit => bit == '1'));
                else if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out number)
                    || number > (address ? (ipv6 ? 128 : 32) : ushort.MaxValue))
                    throw new UsageException("Invalid prefix, subnet mask or metric.");
                if (address && number == 0)
                    throw new UsageException("An address needs a prefix of at least 1 (a /0 or 0.0.0.0 mask covers every network).");
                items.Add(new TpfIpv6Entry(ip, number));
            }
            return items.ToArray();
        }

        internal static Dictionary<string, object?> Describe(NetworkPresetSettings s)
        {
            var v4 = s.Ipv4;
            var v6 = s.Ipv6;
            return new Dictionary<string, object?>
            {
                ["ip4"] = v4 == null ? "exclude" : v4.UseDhcp ? "dhcp" : v4.Addresses?.Select(e => e.Address + "/" + e.Mask).ToArray(),
                ["gw4"] = v4?.Gateways?.Select(e => e.Address + "/" + e.Metric).ToArray(),
                ["dns4"] = v4?.Dns,
                ["ip6"] = v6 == null ? "exclude" : v6.UseDhcp ? "dhcp" : v6.Addresses?.Select(e => e.Address + "/" + e.Value).ToArray(),
                ["gw6"] = v6?.Gateways?.Select(e => e.Address + "/" + e.Value).ToArray(),
                ["dns6"] = v6?.Dns,
                ["proxy"] = s.Proxy == null ? "exclude" : s.Proxy.Enabled ? WindowsProxySettings.FormatPresetEndpoint(s.Proxy.Server, s.Proxy.Port) : "off"
            };
        }
    }
}
