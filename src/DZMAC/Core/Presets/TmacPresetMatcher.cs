using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Dzmac.Core.Presets
{
    /// <summary>
    ///     TMAC's Presets frame caption, "Network Connection Presets (file) [preset]" (U16:2423-2424): the bracket names the
    ///     first preset that matches the selected connection, or "No Match". In the VM (December 6) the default file showed
    ///     [Original MAC Address] for every unchanged adapter and [Random MAC Address] once Ethernet 2 had a changed address.
    /// </summary>
    internal static class TmacPresetMatcher
    {
        internal sealed class ConnectionState
        {
            public bool MacChanged { get; set; }
            public string ActiveMac { get; set; } = string.Empty;
            public bool DhcpEnabled { get; set; }
            public IReadOnlyList<string> Ipv4Addresses { get; set; } = Array.Empty<string>();
            public IReadOnlyList<string> Ipv4Gateways { get; set; } = Array.Empty<string>();
            public IReadOnlyList<string> Ipv4Dns { get; set; } = Array.Empty<string>();
        }

        public static string Caption(string? presetFilePath, IEnumerable<TpfPreset> presets, ConnectionState? state)
        {
            var match = state is null ? null : presets.FirstOrDefault(preset => Matches(preset, state));
            return $"Network Connection Presets ({Path.GetFileName(presetFilePath ?? string.Empty)}) [{match?.Name ?? "No Match"}]";
        }

        internal static bool Matches(TpfPreset preset, ConnectionState state)
        {
            if (!MacMatches(preset, state))
            {
                return false;
            }

            var ipv4 = ReadIpv4(preset);
            return ipv4 is not { Included: true } || Ipv4Matches(ipv4, state);
        }

        private static bool MacMatches(TpfPreset preset, ConnectionState state)
        {
            switch (preset.MacMode)
            {
                case TpfMacMode.Original:
                    return !state.MacChanged;
                case TpfMacMode.Random:
                case TpfMacMode.RandomWith02:
                    return state.MacChanged;
                case TpfMacMode.Custom:
                    return string.Equals(Hex(preset.CustomMac), Hex(state.ActiveMac), StringComparison.OrdinalIgnoreCase);
                default:
                    return true;
            }
        }

        private static bool Ipv4Matches(TpfNativeIpv4Settings ipv4, ConnectionState state)
        {
            if (ipv4.UseDhcp)
            {
                return state.DhcpEnabled;
            }

            if (state.DhcpEnabled)
            {
                return false;
            }

            return SameSet(ipv4.Addresses?.Select(entry => entry.Address), state.Ipv4Addresses)
                && (ipv4.Gateways is not { Length: > 0 } gateways || SameSet(gateways.Select(entry => entry.Address), state.Ipv4Gateways))
                && (ipv4.Dns is not { Length: > 0 } dns || SameSet(dns, state.Ipv4Dns));
        }

        private static TpfNativeIpv4Settings? ReadIpv4(TpfPreset preset)
        {
            if (preset.EditedNativeIpv4 is not null)
            {
                return preset.EditedNativeIpv4;
            }

            if (preset.NativeRecord is TmacTpfSourceRecord native)
            {
                return TmacTpfLayout.ReadIpv4(native);
            }

            return preset.Ipv4 is { Enabled: true } compact
                ? new TpfNativeIpv4Settings
                {
                    Included = true,
                    UseDhcp = !compact.IsStatic,
                    Addresses = compact.IsStatic ? new[] { (compact.Address, compact.SubnetMask) } : null,
                    Gateways = compact.IsStatic && compact.GatewayEnabled ? new[] { (compact.DefaultGateway, compact.GatewayMetric) } : null,
                    Dns = compact.DnsEnabled ? new[] { compact.PrimaryDnsServer } : null,
                }
                : null;
        }

        private static bool SameSet(IEnumerable<string>? expected, IEnumerable<string> actual)
        {
            var left = new HashSet<string>((expected ?? Array.Empty<string>()).Select(FirstToken), StringComparer.OrdinalIgnoreCase);
            var right = new HashSet<string>(actual.Select(FirstToken), StringComparer.OrdinalIgnoreCase);
            return left.SetEquals(right);
        }

        private static string FirstToken(string value) => (value ?? string.Empty).Trim().Split(' ')[0];

        private static string Hex(string? value) => new string((value ?? string.Empty).Where(Uri.IsHexDigit).ToArray());
    }
}
