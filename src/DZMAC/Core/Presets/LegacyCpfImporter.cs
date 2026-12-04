using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Dzmac.Core.Presets
{
    internal static class LegacyCpfImporter
    {
        public static TpfFile LoadNetworkPresets(string path) => ConvertNetworkPresets(LegacyCpfReader.Load(path));

        public static TpfFile LoadForImport(string path, out bool isLegacy)
        {
            var extension = Path.GetExtension(path);
            isLegacy = string.Equals(extension, ".cpf", StringComparison.OrdinalIgnoreCase);
            if (isLegacy)
                return LoadNetworkPresets(path);

            var data = File.ReadAllBytes(path);
            var modern = TpfSerializer.Load(data);
            if (modern.SourceUsesTmacLayout || modern.Presets.Count != 0 ||
                !string.Equals(extension, ".tpf", StringComparison.OrdinalIgnoreCase))
                return modern;

            // TMAC 4.5 shipped a legacy preset under the .tpf extension. Its
            // count also looks like a modern empty file; the header alone is ambiguous.
            LegacyCpfFile old;
            using var stream = new MemoryStream(data, writable: false);
            try
            {
                old = LegacyCpfReader.Read(stream);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException)
            {
                return modern;
            }

            // The legacy reader verifies the record count, all field boundaries,
            // and EOF. Require named records before switching import formats.
            if (old.Presets.Count == 0 || old.Presets.Any(p => string.IsNullOrWhiteSpace(p.Name) || p.Name.Any(char.IsControl)))
                return modern;

            var converted = ConvertNetworkPresets(old);
            isLegacy = true;
            return converted;
        }

        public static TpfFile ConvertNetworkPresets(LegacyCpfFile source) =>
            TpfSerializer.CreateNativeFile(source.Presets.Select(ConvertPreset));

        private static TpfPreset ConvertPreset(LegacyCpfPreset source)
        {
            var ipv4 = new TpfNativeIpv4Settings
            {
                Included = source.ImportsDhcp || source.ImportsAddresses || source.ImportsGateways || source.ImportsDnsServers,
                UseDhcp = source.ImportsDhcp,
                Addresses = source.ImportsAddresses ? ConvertAddresses(source) : null,
                Gateways = source.ImportsGateways ? ConvertGateways(source) : null,
                Dns = source.ImportsDnsServers
                    ? source.DnsServers.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => ParseAddress(source, value, "DNS server")).ToArray()
                    : null,
            };
            var proxy = new TpfProxySettings
            {
                Included = source.ImportsProxy,
                Enabled = source.ImportedProxyIsEnabled,
            };
            if (proxy.Enabled)
            {
                proxy.Server = source.ProxyServer!.Trim();
                proxy.Port = source.ProxyPort.GetValueOrDefault();
                if (Uri.CheckHostName(proxy.Server) == UriHostNameType.Unknown || proxy.Port < 1 || proxy.Port > 65535)
                {
                    throw InvalidField(source, "HTTP proxy");
                }
            }

            var mode = ReadImportedMacMode(source);
            return new TpfPreset
            {
                Name = source.Name.Trim(),
                MacMode = mode,
                CustomMac = mode == TpfMacMode.Custom ? source.CustomAddress : string.Empty,
                EditedNativeIpv4 = ipv4,
                EditedProxy = proxy,
            };
        }

        private static TpfMacMode ReadImportedMacMode(LegacyCpfPreset source)
        {
            if (!source.ImportsMac)
                return TpfMacMode.Excluded;
            if (source.UsesRandomMac)
                return TpfMacMode.Random;
            return source.CustomAddress.Length == 0 ? TpfMacMode.Original : TpfMacMode.Custom;
        }

        private static (string Address, string Mask)[] ConvertAddresses(LegacyCpfPreset source)
        {
            if (source.Addresses.Length != source.SubnetMasks.Length)
            {
                throw InvalidField(source, "IPv4 address and subnet mask lists");
            }

            var addresses = new List<(string Address, string Mask)>();
            for (var i = 0; i < source.Addresses.Length; i++)
            {
                var value = source.Addresses[i].Trim();
                var mask = source.SubnetMasks[i].Trim();
                if (value.Length == 0 && mask.Length == 0)
                {
                    continue;
                }

                if (!IpAddressValidator.TryValidateIpv4SubnetMask(mask, out var normalizedMask))
                {
                    throw InvalidField(source, "IPv4 subnet mask");
                }

                addresses.Add((ParseAddress(source, value, "IPv4 address"), normalizedMask));
            }

            return addresses.ToArray();
        }

        private static (string Address, int Metric)[] ConvertGateways(LegacyCpfPreset source)
        {
            var gateways = new List<(string Address, int Metric)>();
            for (var i = 0; i < source.Gateways.Length; i++)
            {
                var value = source.Gateways[i].Trim();
                if (value.Length == 0)
                {
                    continue;
                }

                var metric = 0;
                if (i < source.Metrics.Length && !string.IsNullOrWhiteSpace(source.Metrics[i])
                    && (!int.TryParse(source.Metrics[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out metric) || metric < 0))
                {
                    throw InvalidField(source, "gateway metric");
                }

                gateways.Add((ParseAddress(source, value, "IPv4 gateway"), metric));
            }

            return gateways.ToArray();
        }

        private static string ParseAddress(LegacyCpfPreset source, string value, string field) =>
            IpAddressValidator.TryValidateIpv4Address(value.Trim(), out var address)
                ? address
                : throw InvalidField(source, field);

        private static InvalidDataException InvalidField(LegacyCpfPreset source, string field) =>
            new InvalidDataException($"Legacy preset '{source.Name}' contains an invalid {field}.");
    }
}
