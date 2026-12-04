using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Dzmac.Core.Presets
{
    internal static class TmacTpfLayout
    {
        private const byte FileVersion = 1;
        private const byte RecordVersion = 1;

        internal readonly struct Record
        {
            public Record(int start, int settingsStart, int ipv4Start, int ipv4End, int proxyStart, int end, bool canReadIpv4, bool canEditIpv4)
            {
                Start = start;
                SettingsStart = settingsStart;
                Ipv4Start = ipv4Start;
                Ipv4End = ipv4End;
                ProxyStart = proxyStart;
                End = end;
                CanReadIpv4 = canReadIpv4;
                CanEditIpv4 = canEditIpv4;
            }

            public int Start { get; }
            public int SettingsStart { get; }
            public int Ipv4Start { get; }
            public int Ipv4End { get; }
            public int ProxyStart { get; }
            public int End { get; }
            public bool CanReadIpv4 { get; }
            public bool CanEditIpv4 { get; }
        }

        public static Record[]? ReadRecords(byte[] bytes)
        {
            if (bytes.Length < 3 || bytes[0] != FileVersion)
            {
                return null;
            }

            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
            reader.ReadByte();
            var count = reader.ReadInt16();
            const int minimumRecordBytes = 36;
            if (count < 0 || count > (bytes.Length - 3) / minimumRecordBytes)
            {
                return null;
            }

            try
            {
                var records = new Record[count];
                for (var i = 0; i < records.Length; i++)
                {
                    var start = (int)reader.BaseStream.Position;
                    if (reader.ReadByte() != RecordVersion)
                    {
                        return null;
                    }

                    SkipString(reader);
                    var settingsStart = (int)reader.BaseStream.Position;
                    reader.ReadByte();
                    SkipString(reader);

                    var ipv4Start = (int)reader.BaseStream.Position;
                    var ipv4Enabled = ReadFlag(reader);
                    var dhcp = ReadFlag(reader);
                    var addressCount = SkipEntries(reader, r =>
                    {
                        SkipString(r);
                        SkipString(r);
                    });
                    var gatewayCount = SkipEntries(reader, r =>
                    {
                        SkipString(r);
                        r.ReadInt32();
                    });
                    var dnsCount = SkipEntries(reader, SkipString);
                    var ipv4End = (int)reader.BaseStream.Position;
                    var canReadIpv4 = ipv4Enabled && dnsCount <= 1 && (dhcp
                        ? addressCount <= 0 && gatewayCount <= 0
                        : addressCount == 1 && gatewayCount <= 1);
                    // An explicit empty collection is distinct from an absent collection in TMAC.
                    var canEditIpv4 = ipv4Enabled
                        ? canReadIpv4 && addressCount != 0 && gatewayCount != 0 && dnsCount != 0
                        : addressCount == -1 && gatewayCount == -1 && dnsCount == -1;

                    ReadFlag(reader);
                    ReadFlag(reader);
                    SkipEntries(reader, r => SkipBytes(r, 16 + sizeof(int)));
                    SkipEntries(reader, r => SkipBytes(r, 16 + sizeof(int)));
                    SkipEntries(reader, SkipString);

                    var proxyStart = (int)reader.BaseStream.Position;
                    ReadFlag(reader);
                    ReadFlag(reader);
                    SkipString(reader);
                    reader.ReadInt32();
                    records[i] = new Record(start, settingsStart, ipv4Start, ipv4End, proxyStart, (int)reader.BaseStream.Position,
                        canReadIpv4, canEditIpv4);
                }

                return reader.BaseStream.Position == bytes.Length ? records : null;
            }
            catch (Exception ex) when (ex is EndOfStreamException || ex is InvalidDataException)
            {
                return null;
            }
        }

        public static IEnumerable<KeyValuePair<string, string>> ReadPreviewProperties(TpfPreset preset, TmacTpfSourceRecord record)
        {
            if (!record.Layout.CanReadIpv4 || preset.EditedNativeIpv4 is not null)
            {
                var ipv4 = preset.EditedNativeIpv4 ?? ReadIpv4(record);
                if (ipv4.Included || ipv4.UseDhcp || ipv4.Addresses?.Length > 0 || ipv4.Gateways?.Length > 0 || ipv4.Dns?.Length > 0)
                {
                    var mode = ipv4.Included ? (ipv4.UseDhcp ? "DHCP" : "Manual") : "Excluded";
                    yield return new KeyValuePair<string, string>("IPv4 (stored)", mode);
                    foreach (var address in ipv4.Addresses ?? Array.Empty<(string Address, string Mask)>())
                    {
                        yield return new KeyValuePair<string, string>("IPv4 address", $"{address.Address} ({address.Mask})");
                    }
                    foreach (var gateway in ipv4.Gateways ?? Array.Empty<(string Address, int Metric)>())
                    {
                        yield return new KeyValuePair<string, string>("IPv4 gateway", $"{gateway.Address} (metric {gateway.Metric.ToString(CultureInfo.InvariantCulture)})");
                    }
                    foreach (var server in ipv4.Dns ?? Array.Empty<string>())
                    {
                        yield return new KeyValuePair<string, string>("IPv4 DNS server", server);
                    }
                }
            }

            var ipv6 = preset.EditedIpv6 ?? ReadIpv6(record);
            if (ipv6.Included || ipv6.UseDhcp || ipv6.Addresses?.Length > 0 || ipv6.Gateways?.Length > 0 || ipv6.Dns?.Length > 0)
            {
                var mode = ipv6.Included ? (ipv6.UseDhcp ? "DHCP" : "Manual") : "Excluded";
                yield return new KeyValuePair<string, string>("IPv6 (stored)", mode);
                foreach (var address in ipv6.Addresses ?? Array.Empty<TpfIpv6Entry>())
                {
                    yield return new KeyValuePair<string, string>("IPv6 address", $"{address.Address}/{address.Value.ToString(CultureInfo.InvariantCulture)}");
                }
                foreach (var gateway in ipv6.Gateways ?? Array.Empty<TpfIpv6Entry>())
                {
                    yield return new KeyValuePair<string, string>("IPv6 gateway", $"{gateway.Address} (metric {gateway.Value.ToString(CultureInfo.InvariantCulture)})");
                }
                foreach (var server in ipv6.Dns ?? Array.Empty<string>())
                {
                    yield return new KeyValuePair<string, string>("IPv6 DNS server", server);
                }
            }

            var proxy = preset.EditedProxy ?? ReadProxy(record);
            if (proxy.Included || proxy.Enabled || proxy.Server.Length != 0 || proxy.Port != 0)
            {
                var mode = proxy.Included ? (proxy.Enabled ? "Enabled" : "Disabled") : "Excluded";
                yield return new KeyValuePair<string, string>("HTTP proxy (stored)", mode);
                if (proxy.Server.Length != 0)
                {
                    yield return new KeyValuePair<string, string>("Proxy server", proxy.Server);
                }
                if (proxy.Server.Length != 0 || proxy.Port != 0)
                {
                    yield return new KeyValuePair<string, string>("Proxy port", proxy.Port.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        public static TpfNativeIpv4Settings ReadIpv4(TmacTpfSourceRecord record)
        {
            var start = record.Layout.Ipv4Start;
            using var reader = new BinaryReader(new MemoryStream(record.Payload, start, record.Layout.Ipv4End - start, writable: false));
            return new TpfNativeIpv4Settings
            {
                Included = ReadFlag(reader),
                UseDhcp = ReadFlag(reader),
                Addresses = ReadEntries(reader, r => (ReadString(r), ReadString(r))),
                Gateways = ReadEntries(reader, r => (ReadString(r), r.ReadInt32())),
                Dns = ReadEntries(reader, ReadString),
            };
        }

        public static TpfIpv6Settings ReadIpv6(TmacTpfSourceRecord record)
        {
            var start = record.Layout.Ipv4End;
            using var reader = new BinaryReader(new MemoryStream(record.Payload, start, record.Layout.ProxyStart - start, writable: false));
            return new TpfIpv6Settings
            {
                Included = ReadFlag(reader),
                UseDhcp = ReadFlag(reader),
                Addresses = ReadEntries(reader, ReadIpv6Entry),
                Gateways = ReadEntries(reader, ReadIpv6Entry),
                Dns = ReadEntries(reader, ReadString),
            };
        }

        public static TpfProxySettings ReadProxy(TmacTpfSourceRecord record)
        {
            var start = record.Layout.ProxyStart;
            using var reader = new BinaryReader(new MemoryStream(record.Payload, start, record.Layout.End - start, writable: false));
            return new TpfProxySettings
            {
                Included = ReadFlag(reader),
                Enabled = ReadFlag(reader),
                Server = ReadString(reader),
                Port = reader.ReadInt32(),
            };
        }

        public static void WriteIpv4(BinaryWriter writer, TpfNativeIpv4Settings ipv4)
        {
            writer.Write(ipv4.Included);
            writer.Write(ipv4.UseDhcp);
            WriteEntries(writer, ipv4.Addresses, (output, entry) =>
            {
                WriteString(output, entry.Address);
                WriteString(output, entry.Mask);
            });
            WriteEntries(writer, ipv4.Gateways, (output, entry) =>
            {
                WriteString(output, entry.Address);
                output.Write(entry.Metric);
            });
            WriteEntries(writer, ipv4.Dns, WriteString);
        }

        public static void WriteIpv6(BinaryWriter writer, TpfIpv6Settings ipv6)
        {
            writer.Write(ipv6.Included);
            writer.Write(ipv6.UseDhcp);
            WriteEntries(writer, ipv6.Addresses, WriteIpv6Entry);
            WriteEntries(writer, ipv6.Gateways, WriteIpv6Entry);
            WriteEntries(writer, ipv6.Dns, WriteString);
        }

        public static void WriteProxy(BinaryWriter writer, TpfProxySettings proxy)
        {
            writer.Write(proxy.Included);
            writer.Write(proxy.Enabled);
            WriteString(writer, proxy.Server);
            writer.Write(proxy.Port);
        }

        private static TpfIpv6Entry ReadIpv6Entry(BinaryReader reader) =>
            new TpfIpv6Entry(ReadIpv6Address(reader), reader.ReadInt32());

        private static void WriteIpv6Entry(BinaryWriter writer, TpfIpv6Entry entry)
        {
            var bytes = entry.Address.GetAddressBytes();
            if (bytes.Length != 16 || entry.Address.ScopeId != 0)
            {
                throw new InvalidDataException("Expected an IPv6 address without a scope ID.");
            }

            writer.Write(bytes);
            writer.Write(entry.Value);
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            var bytes = Encoding.Unicode.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static void WriteEntries<T>(BinaryWriter writer, T[]? entries, Action<BinaryWriter, T> writeEntry)
        {
            writer.Write(checked((short)(entries?.Length ?? -1)));
            if (entries is null)
            {
                return;
            }

            foreach (var entry in entries)
            {
                writeEntry(writer, entry);
            }
        }

        private static bool ReadFlag(BinaryReader reader)
        {
            var flag = reader.ReadByte();
            if (flag > 1)
            {
                throw new InvalidDataException("Invalid native preset flags.");
            }

            return flag == 1;
        }

        private static int SkipEntries(BinaryReader reader, Action<BinaryReader> skipEntry)
        {
            var count = ReadEntryCount(reader);
            for (var i = 0; i < count; i++)
            {
                skipEntry(reader);
            }

            return count;
        }

        private static T[]? ReadEntries<T>(BinaryReader reader, Func<BinaryReader, T> readEntry)
        {
            var count = ReadEntryCount(reader);
            if (count < 0)
            {
                return null;
            }

            var result = new T[count];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = readEntry(reader);
            }

            return result;
        }

        private static int ReadEntryCount(BinaryReader reader)
        {
            var count = reader.ReadInt16();
            if (count < -1)
            {
                throw new InvalidDataException("Invalid native preset entry count.");
            }

            return count;
        }

        private static IPAddress ReadIpv6Address(BinaryReader reader)
        {
            var bytes = reader.ReadBytes(16);
            if (bytes.Length != 16)
            {
                throw new EndOfStreamException();
            }

            return new IPAddress(bytes);
        }

        private static string ReadString(BinaryReader reader) =>
            Encoding.Unicode.GetString(reader.ReadBytes(ReadStringLength(reader)));

        private static void SkipString(BinaryReader reader) => SkipBytes(reader, ReadStringLength(reader));

        private static int ReadStringLength(BinaryReader reader)
        {
            var length = reader.ReadInt32();
            if (length < 0 || (length & 1) != 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
            {
                throw new InvalidDataException("Invalid native preset string length.");
            }

            return length;
        }

        private static void SkipBytes(BinaryReader reader, int length)
        {
            if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
            {
                throw new EndOfStreamException();
            }

            reader.BaseStream.Position += length;
        }
    }
}
