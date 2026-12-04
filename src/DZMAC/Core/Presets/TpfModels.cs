using System;
using System.Collections.Generic;
using System.Net;

namespace Dzmac.Core.Presets
{
    internal enum TpfMacMode : byte
    {
        Excluded = 0x00,
        Random = 0x01,
        Original = 0x02,
        Custom = 0x03,
        RandomWith02 = 0x04
    }

    internal sealed class TpfIpv4Settings
    {
        public bool Enabled { get; set; }
        public bool IsStatic { get; set; }
        public string Address { get; set; } = string.Empty;
        public string SubnetMask { get; set; } = string.Empty;
        public bool GatewayEnabled { get; set; }
        public string DefaultGateway { get; set; } = string.Empty;
        public int GatewayMetric { get; set; }
        public bool DnsEnabled { get; set; }
        public string PrimaryDnsServer { get; set; } = string.Empty;
    }

    internal sealed class TpfNativeIpv4Settings
    {
        public bool Included { get; set; }
        public bool UseDhcp { get; set; }
        public (string Address, string Mask)[]? Addresses { get; set; }
        public (string Address, int Metric)[]? Gateways { get; set; }
        public string[]? Dns { get; set; }
    }

    internal readonly struct TpfIpv6Entry
    {
        public TpfIpv6Entry(IPAddress address, int value)
        {
            Address = address;
            Value = value;
        }

        public IPAddress Address { get; }
        public int Value { get; }
    }

    internal sealed class TpfIpv6Settings
    {
        public bool Included { get; set; }
        public bool UseDhcp { get; set; }
        public TpfIpv6Entry[]? Addresses { get; set; }
        public TpfIpv6Entry[]? Gateways { get; set; }
        public string[]? Dns { get; set; }
    }

    internal sealed class TpfProxySettings
    {
        public bool Included { get; set; }
        public bool Enabled { get; set; }
        public string Server { get; set; } = string.Empty;
        public int Port { get; set; }
    }

    internal sealed class TpfPreset
    {
        public string Name { get; set; } = string.Empty;
        public TpfMacMode MacMode { get; set; }
        public string CustomMac { get; set; } = string.Empty;
        public TpfIpv4Settings? Ipv4 { get; set; }
        public TmacTpfSourceRecord? NativeRecord { get; set; }
        public TpfNativeIpv4Settings? EditedNativeIpv4 { get; set; }
        public TpfIpv6Settings? EditedIpv6 { get; set; }
        public TpfProxySettings? EditedProxy { get; set; }
    }

    internal sealed class TmacTpfSourceRecord
    {
        public TmacTpfSourceRecord(byte[] payload, TmacTpfLayout.Record layout, string name, byte[] modeledMac, byte[] modeledIpv4)
        {
            Payload = payload;
            Layout = layout;
            Name = name;
            ModeledMac = modeledMac;
            ModeledIpv4 = modeledIpv4;
        }

        public byte[] Payload { get; }
        public TmacTpfLayout.Record Layout { get; }
        public string Name { get; }
        public byte[] ModeledMac { get; }
        public byte[] ModeledIpv4 { get; }
    }

    internal sealed class TpfFile
    {
        public byte Version { get; set; } = 0x01;
        public byte Reserved { get; set; }
        public byte SelectedPresetIndex { get; set; }
        public List<TpfPreset> Presets { get; } = new List<TpfPreset>();
        public List<string> ParseWarnings { get; } = new List<string>();
        public byte[]? SourcePayload { get; set; }
        public byte[]? SourceSupportedSubset { get; set; }
        public bool SourceUsesTmacLayout { get; set; }
        public bool SourceNativeRecordsCaptured { get; set; }
    }

    internal static class TpfPresetFormatter
    {
        public static string ToMacDisplay(TpfPreset preset)
        {
            if (preset is null)
            {
                throw new ArgumentNullException(nameof(preset));
            }

            return preset.MacMode switch
            {
                TpfMacMode.Excluded => "Excluded",
                TpfMacMode.Random => "Use Random",
                TpfMacMode.Original => "Use Original",
                TpfMacMode.Custom => $"Use Custom ({preset.CustomMac})",
                TpfMacMode.RandomWith02 => "Use Random (with 0x02 as first octet)",
                _ => $"Unknown mode 0x{((byte)preset.MacMode):X2}",
            };
        }

        public static IEnumerable<KeyValuePair<string, string>> ToProperties(TpfPreset preset)
        {
            if (preset is null)
            {
                throw new ArgumentNullException(nameof(preset));
            }

            if (preset.MacMode != TpfMacMode.Excluded)
            {
                yield return new KeyValuePair<string, string>("MAC Address", ToMacDisplay(preset));
            }

            if (preset.EditedNativeIpv4 is null && preset.Ipv4 is { Enabled: true } && (preset.NativeRecord is null || preset.NativeRecord.Layout.CanReadIpv4))
            {
                yield return new KeyValuePair<string, string>("IPv4 mode", preset.Ipv4.IsStatic ? "Static" : "DHCP");
                if (!string.IsNullOrWhiteSpace(preset.Ipv4.Address) || !string.IsNullOrWhiteSpace(preset.Ipv4.SubnetMask))
                {
                    yield return new KeyValuePair<string, string>("IPv4 Address", $"{preset.Ipv4.Address} ({preset.Ipv4.SubnetMask})");
                }

                if (preset.Ipv4.GatewayEnabled && !string.IsNullOrWhiteSpace(preset.Ipv4.DefaultGateway))
                {
                    yield return new KeyValuePair<string, string>("IPv4 Default Gateway", $"{preset.Ipv4.DefaultGateway} ({preset.Ipv4.GatewayMetric})");
                }

                if (preset.Ipv4.DnsEnabled && !string.IsNullOrWhiteSpace(preset.Ipv4.PrimaryDnsServer))
                {
                    yield return new KeyValuePair<string, string>("IPv4 DNS Server", preset.Ipv4.PrimaryDnsServer);
                }
            }

            if (preset.NativeRecord is TmacTpfSourceRecord native)
            {
                foreach (var property in TmacTpfLayout.ReadPreviewProperties(preset, native))
                {
                    yield return property;
                }
            }
        }
    }
}
