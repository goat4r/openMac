using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Dzmac.Core.Presets
{
    internal sealed class LegacyCpfFile
    {
        public LegacyCpfFile(byte version, IReadOnlyList<LegacyCpfPreset> presets)
        {
            Version = version;
            Presets = presets;
        }

        public byte Version { get; }
        public IReadOnlyList<LegacyCpfPreset> Presets { get; }
    }

    internal sealed class LegacyCpfPreset
    {
        public string Name { get; set; } = string.Empty;
        public byte Flags { get; set; }
        public string CustomAddress { get; set; } = string.Empty;
        public string[] Addresses { get; set; } = Array.Empty<string>();
        public string[] SubnetMasks { get; set; } = Array.Empty<string>();
        public string[] Gateways { get; set; } = Array.Empty<string>();
        public string[] Metrics { get; set; } = Array.Empty<string>();
        public string[] DnsServers { get; set; } = Array.Empty<string>();
        public string? ProxyServer { get; set; }
        public int? ProxyPort { get; set; }

        // The historical writers use a separate MAC flag. TMAC v6's importer reads the DNS flag in its place.
        public bool ImportsMac => (Flags & 0x02) != 0;
        public bool UsesRandomMac => (Flags & 0x04) != 0;

        // The v6 legacy importer handles DHCP before the individual IPv4 groups.
        public bool ImportsDhcp => (Flags & 0x01) != 0;
        public bool ImportsAddresses => !ImportsDhcp && (Flags & 0x08) != 0;
        public bool ImportsGateways => !ImportsDhcp && (Flags & 0x10) != 0;
        public bool ImportsDnsServers => !ImportsDhcp && (Flags & 0x20) != 0;
        public bool ImportsProxy => (Flags & 0x40) != 0;
        public bool ImportedProxyIsEnabled => ImportsProxy && !string.IsNullOrEmpty(ProxyServer);
    }

    internal static class LegacyCpfReader
    {
        private const int MaxFileBytes = 1024 * 1024;

        public static LegacyCpfFile Load(string path)
        {
            using var stream = File.OpenRead(path);
            return Read(stream);
        }

        internal static LegacyCpfFile Read(Stream stream)
        {
            if (RemainingBytes(stream) > MaxFileBytes)
            {
                throw new InvalidDataException("The legacy preset file exceeds the supported size.");
            }

            using var reader = new BinaryReader(stream, Encoding.Default, leaveOpen: true);
            var header = reader.ReadUInt32();
            var version = (byte)(header >> 24);
            var count = (int)(header & 0x00FFFFFF);
            if (version > 1)
            {
                throw new InvalidDataException($"Legacy preset version {version} is unsupported.");
            }

            var minimumRecordSize = version == 0 ? 15 : 21;
            if (count > short.MaxValue || count > RemainingBytes(stream) / minimumRecordSize)
            {
                throw new InvalidDataException("The preset count exceeds the supported file bounds.");
            }

            var presets = new List<LegacyCpfPreset>(count);
            for (var i = 0; i < count; i++)
            {
                var preset = new LegacyCpfPreset
                {
                    Name = ReadString(reader),
                    Flags = reader.ReadByte(),
                    CustomAddress = ReadString(reader),
                    Addresses = ReadArray(reader),
                    SubnetMasks = ReadArray(reader),
                    Gateways = ReadArray(reader),
                    Metrics = ReadArray(reader),
                    DnsServers = ReadArray(reader)
                };

                if (version == 1)
                {
                    preset.ProxyServer = ReadString(reader);
                    preset.ProxyPort = reader.ReadInt32();
                }

                presets.Add(preset);
            }

            if (RemainingBytes(stream) != 0)
            {
                throw new InvalidDataException("Unexpected data follows the last legacy preset.");
            }

            return new LegacyCpfFile(version, presets);
        }

        private static string[] ReadArray(BinaryReader reader)
        {
            var rank = reader.ReadUInt16();
            if (rank == 0)
            {
                return Array.Empty<string>();
            }

            if (rank != 1)
            {
                throw new InvalidDataException("The legacy preset contains an unsupported array rank.");
            }

            var count = reader.ReadUInt32();
            reader.ReadInt32(); // The lower bound does not change the stored item order.
            if (count > RemainingBytes(reader.BaseStream) / sizeof(ushort))
            {
                throw new InvalidDataException("A preset array count exceeds the remaining file data.");
            }

            var values = new string[(int)count];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = ReadString(reader);
            }

            return values;
        }

        private static string ReadString(BinaryReader reader)
        {
            var length = reader.ReadUInt16();
            if (length > RemainingBytes(reader.BaseStream))
            {
                throw new EndOfStreamException("The legacy preset ends inside a string.");
            }

            var data = reader.ReadBytes(length);
            if (data.Length != length)
            {
                throw new EndOfStreamException("The legacy preset ends inside a string.");
            }

            return Encoding.Default.GetString(data);
        }

        private static long RemainingBytes(Stream stream) => stream.Length - stream.Position;
    }
}
