using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Dzmac.Core.Presets
{
    internal static class TpfSerializer
    {
        private static readonly Encoding Utf16Le = Encoding.Unicode;
        private const int MaxTpfFileBytes = 1024 * 1024;
        private const int MaxPresetNameChars = 128;
        private const int MaxCustomMacChars = 32;
        private const int MaxIpv4FieldChars = 64;
        private const int SelectedIndexOffset = 3;

        public static TpfFile Load(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            Diagnostics.Info("tpf_load_start", ("path", path));
            return Load(File.ReadAllBytes(path));
        }

        public static TpfFile Load(byte[] bytes)
        {
            if (bytes is null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            Diagnostics.Info("tpf_parse_start", ("payloadLength", bytes.Length));

            if (bytes.Length > MaxTpfFileBytes)
            {
                Diagnostics.Warning("tpf_parse_rejected", "TPF payload exceeds configured size limit.", ("payloadLength", bytes.Length), ("sizeLimit", MaxTpfFileBytes));
                throw new InvalidDataException($"TPF file is too large. Maximum supported size is {MaxTpfFileBytes} bytes.");
            }

            var nativeRecords = TmacTpfLayout.ReadRecords(bytes);
            var nativeLayout = nativeRecords is not null;
            if (!nativeLayout && bytes.Length < 4)
            {
                Diagnostics.Warning("tpf_parse_rejected", "TPF payload is below minimum header size.", ("payloadLength", bytes.Length));
                throw new InvalidDataException("TPF file is too small.");
            }

            var file = new TpfFile
            {
                Version = bytes[0],
                Reserved = nativeLayout ? (byte)0 : bytes[2],
                SelectedPresetIndex = nativeLayout ? (byte)0 : bytes[SelectedIndexOffset],
                SourceUsesTmacLayout = nativeLayout
            };

            var declaredCount = nativeRecords?.Length ?? bytes[1];
            var offset = 4;

            for (var i = 0; i < declaredCount && (nativeLayout || offset < bytes.Length); i++)
            {
                TmacTpfLayout.Record? nativeRecord = null;
                if (nativeRecords is not null)
                {
                    nativeRecord = nativeRecords[i];
                    offset = nativeRecord.Value.Start + 1;
                }

                var presetStart = offset;
                try
                {
                    var preset = ReadPreset(bytes, ref offset, nativeRecord);
                    if (preset is not null)
                    {
                        file.Presets.Add(preset);
                    }

                    if (!nativeLayout && i < declaredCount - 1 && offset < bytes.Length)
                    {
                        var nextHeaderLength = ReadInt32At(bytes, offset);
                        var looksLikeNextPreset = nextHeaderLength > 0
                                                  && (nextHeaderLength % 2) == 0
                                                  && offset + 4 + nextHeaderLength + 5 <= bytes.Length;
                        if (!looksLikeNextPreset)
                        {
                            var nextOffset = FindNextPresetOffset(bytes, offset);
                            if (nextOffset > offset)
                            {
                                file.ParseWarnings.Add($"Skipped unsupported preset residual bytes at 0x{offset:X}.");
                                Diagnostics.Warning("tpf_parse_warning", "Skipped unsupported preset residual bytes.", ("offset", offset), ("nextOffset", nextOffset), ("presetIndex", i));
                            }

                            offset = nextOffset;
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException)
                {
                    file.ParseWarnings.Add($"Preset index {i} ignored: {ex.Message}");
                    Diagnostics.Warning("tpf_preset_rejected", ex.Message,
                        ("presetIndex", i),
                        ("presetStart", presetStart),
                        ("failureOffset", offset),
                        ("exceptionType", ex.GetType().Name));

                    if (nativeLayout)
                    {
                        continue;
                    }

                    var searchStart = Math.Min(Math.Max(offset, presetStart + 1), bytes.Length);
                    var nextOffset = FindNextPresetOffset(bytes, searchStart);
                    Diagnostics.Warning("tpf_parse_warning", "Preset recovery scan executed.",
                        ("presetIndex", i),
                        ("searchStart", searchStart),
                        ("nextOffset", nextOffset));
                    offset = nextOffset;
                }
            }

            if (file.Presets.Count == 0)
            {
                file.SelectedPresetIndex = 0;
            }
            else if (file.SelectedPresetIndex >= file.Presets.Count)
            {
                file.SelectedPresetIndex = (byte)Math.Max(0, file.Presets.Count - 1);
            }

            if (nativeLayout || file.Presets.Count != declaredCount || file.ParseWarnings.Count > 0 || offset < bytes.Length)
            {
                file.SourcePayload = (byte[])bytes.Clone();
                if (nativeRecords is not null && file.Presets.Count == declaredCount)
                {
                    CaptureNativeRecords(file, nativeRecords);
                    file.SourceNativeRecordsCaptured = true;
                }
                else if (!nativeLayout && declaredCount > 0 && file.Presets.Count == declaredCount)
                {
                    file.SourceSupportedSubset = WriteSupportedSubset(file);
                }
            }

            Diagnostics.Info("tpf_parse_completed",
                ("declaredPresetCount", declaredCount),
                ("parsedPresetCount", file.Presets.Count),
                ("warningCount", file.ParseWarnings.Count));
            return file;
        }

        public static void Save(string path, TpfFile file)
        {
            if (path is null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (file is null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            var payload = Serialize(file, out var preservesSource);
            TpfFile? savedNative = null;
            if (preservesSource && HasNativeRecords(file))
            {
                savedNative = Load(payload);
                if (!savedNative.SourceNativeRecordsCaptured || savedNative.Presets.Count != file.Presets.Count)
                {
                    throw new InvalidDataException("The edited preset data could not be reopened. The file was not saved.");
                }
            }

            File.WriteAllBytes(path, payload);
            if (savedNative is not null)
            {
                file.SourcePayload = savedNative.SourcePayload;
                file.SourceSupportedSubset = null;
                file.SourceUsesTmacLayout = true;
                file.SourceNativeRecordsCaptured = true;
                for (var index = 0; index < file.Presets.Count; index++)
                {
                    var preset = file.Presets[index];
                    var savedPreset = savedNative.Presets[index];
                    preset.NativeRecord = savedPreset.NativeRecord;
                    preset.Ipv4 = savedPreset.Ipv4;
                    ClearNativeEdits(preset);
                }
            }
            else if (!preservesSource)
            {
                file.SourcePayload = null;
                file.SourceSupportedSubset = null;
                file.SourceUsesTmacLayout = false;
                file.SourceNativeRecordsCaptured = false;
                foreach (var preset in file.Presets)
                {
                    preset.NativeRecord = null;
                    ClearNativeEdits(preset);
                }
            }

            Diagnostics.Info("tpf_save_completed", ("path", path), ("presetCount", file.Presets.Count));
        }

        private static void ClearNativeEdits(TpfPreset preset)
        {
            preset.EditedNativeIpv4 = null;
            preset.EditedIpv6 = null;
            preset.EditedProxy = null;
        }

        public static byte[] Save(TpfFile file) => Serialize(file, out _);

        public static TpfFile CreateNativeFile(IEnumerable<TpfPreset> presets)
        {
            var file = new TpfFile();
            file.Presets.AddRange(presets);
            var payload = RewriteNativeRecords(file)
                ?? throw new InvalidDataException("The presets cannot be represented together in the native TPF format.");
            var result = Load(payload);
            if (!result.SourceNativeRecordsCaptured)
            {
                throw new InvalidDataException(result.ParseWarnings.FirstOrDefault() ?? "The converted preset file could not be reopened.");
            }

            return result;
        }

        public static bool WouldDiscardSourceData(TpfFile file)
        {
            if (HasNativeRecords(file))
            {
                return (file.SourcePayload is not null && !file.SourceUsesTmacLayout)
                    || RewriteNativeRecords(file) is null;
            }

            return file.SourcePayload is not null && !MatchesSourceSubset(file, WriteSupportedSubset(file));
        }

        private static byte[] Serialize(TpfFile file, out bool preservesSource)
        {
            if (file is null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            Diagnostics.Info("tpf_save_start", ("presetCount", file.Presets.Count));
            if (HasNativeRecords(file))
            {
                var native = RewriteNativeRecords(file);
                preservesSource = native is not null;
                return native ?? WriteSupportedSubset(file);
            }

            var supported = WriteSupportedSubset(file);
            preservesSource = file.SourcePayload is not null && MatchesSourceSubset(file, supported);
            if (!preservesSource)
            {
                return supported;
            }

            var original = (byte[])file.SourcePayload!.Clone();
            original[SelectedIndexOffset] = supported[SelectedIndexOffset];
            return original;
        }

        private static void CaptureNativeRecords(TpfFile file, TmacTpfLayout.Record[] records)
        {
            var source = file.SourcePayload!;
            using var settings = new MemoryStream();
            for (var i = 0; i < records.Length; i++)
            {
                var preset = file.Presets[i];
                settings.SetLength(0);
                WriteMacSettings(settings, preset);
                var mac = settings.ToArray();
                settings.SetLength(0);
                WriteIpv4(settings, preset.Ipv4);
                preset.NativeRecord = new TmacTpfSourceRecord(source, records[i], preset.Name, mac, settings.ToArray());
            }
        }

        private static bool HasNativeRecords(TpfFile file) =>
            file.SourceUsesTmacLayout || file.Presets.Any(preset => preset.NativeRecord is not null);

        private static byte[]? RewriteNativeRecords(TpfFile file)
        {
            if ((file.SourceUsesTmacLayout && !file.SourceNativeRecordsCaptured) || file.Version != 1
                || file.Reserved != 0 || file.Presets.Count > short.MaxValue)
            {
                return null;
            }

            using var output = new MemoryStream();
            using var writer = new BinaryWriter(output);
            output.WriteByte(file.Version);
            WriteUInt16(output, (ushort)file.Presets.Count);
            using var settings = new MemoryStream();
            foreach (var preset in file.Presets)
            {
                if (output.Length > MaxTpfFileBytes)
                {
                    return null;
                }

                var record = preset.NativeRecord;
                if (record is null)
                {
                    if (!WriteNewNativeRecord(writer, preset))
                    {
                        return null;
                    }

                    continue;
                }

                var source = record.Payload;
                settings.SetLength(0);
                WriteMacSettings(settings, preset);
                var macChanged = !settings.ToArray().SequenceEqual(record.ModeledMac);
                if (macChanged && (preset.MacMode != TpfMacMode.Excluded
                    || !source.Skip(record.Layout.SettingsStart).Take(record.Layout.Ipv4Start - record.Layout.SettingsStart)
                        .SequenceEqual(record.ModeledMac)))
                {
                    return null;
                }

                settings.SetLength(0);
                WriteIpv4(settings, preset.Ipv4);
                var ipv4Changed = !settings.ToArray().SequenceEqual(record.ModeledIpv4);
                var layout = record.Layout;
                if (preset.EditedNativeIpv4 is null && ipv4Changed && (!layout.CanEditIpv4
                    || (preset.Ipv4 is { Enabled: true, IsStatic: false, GatewayEnabled: true })))
                {
                    return null;
                }

                if (string.Equals(preset.Name, record.Name, StringComparison.Ordinal))
                {
                    output.Write(source, layout.Start, layout.SettingsStart - layout.Start);
                }
                else
                {
                    if (!IsValidNativeName(preset.Name))
                    {
                        return null;
                    }

                    output.WriteByte(source[layout.Start]);
                    WriteUtf16String(output, preset.Name);
                }

                if (macChanged)
                {
                    WriteMacSettings(output, preset);
                }
                else
                {
                    output.Write(source, layout.SettingsStart, layout.Ipv4Start - layout.SettingsStart);
                }

                if (preset.EditedNativeIpv4 is TpfNativeIpv4Settings nativeIpv4)
                {
                    TmacTpfLayout.WriteIpv4(writer, nativeIpv4);
                }
                else if (ipv4Changed)
                {
                    WriteNativeIpv4(output, preset.Ipv4);
                }
                else
                {
                    output.Write(source, layout.Ipv4Start, layout.Ipv4End - layout.Ipv4Start);
                }

                if (preset.EditedIpv6 is TpfIpv6Settings ipv6)
                {
                    TmacTpfLayout.WriteIpv6(writer, ipv6);
                }
                else
                {
                    output.Write(source, layout.Ipv4End, layout.ProxyStart - layout.Ipv4End);
                }

                if (preset.EditedProxy is TpfProxySettings proxy)
                {
                    TmacTpfLayout.WriteProxy(writer, proxy);
                }
                else
                {
                    output.Write(source, layout.ProxyStart, layout.End - layout.ProxyStart);
                }
            }

            return output.Length <= MaxTpfFileBytes ? output.ToArray() : null;
        }

        private static bool IsValidNativeName(string name) =>
            !string.IsNullOrWhiteSpace(name)
            && name.Length <= MaxPresetNameChars
            && !HasControlCharacters(name)
            && Utf16Le.GetString(Utf16Le.GetBytes(name)) == name;

        private static bool WriteNewNativeRecord(BinaryWriter writer, TpfPreset preset)
        {
            if (!IsValidNativeName(preset.Name) || !IsSupportedMode((byte)preset.MacMode)
                || (preset.EditedNativeIpv4 is null && preset.Ipv4 is { Enabled: true, IsStatic: false, GatewayEnabled: true }))
            {
                return false;
            }

            writer.Write((byte)1);
            var stream = writer.BaseStream;
            WriteUtf16String(stream, preset.Name);
            WriteMacSettings(stream, preset);
            if (preset.EditedNativeIpv4 is TpfNativeIpv4Settings ipv4)
            {
                TmacTpfLayout.WriteIpv4(writer, ipv4);
            }
            else
            {
                WriteNativeIpv4(stream, preset.Ipv4);
            }

            TmacTpfLayout.WriteIpv6(writer, preset.EditedIpv6 ?? new TpfIpv6Settings());
            TmacTpfLayout.WriteProxy(writer, preset.EditedProxy ?? new TpfProxySettings());
            return true;
        }

        private static bool MatchesSourceSubset(TpfFile file, byte[] supported)
        {
            var original = file.SourceSupportedSubset;
            if (original is null || original.Length != supported.Length)
            {
                return false;
            }

            for (var i = 0; i < supported.Length; i++)
            {
                if (i != SelectedIndexOffset && supported[i] != original[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static byte[] WriteSupportedSubset(TpfFile file)
        {
            using var ms = new MemoryStream();
            if (file.Presets.Count > 255)
            {
                Diagnostics.Warning("tpf_preset_count_truncated", "Preset count exceeds 255; extra presets will not be saved.",
                    ("totalCount", file.Presets.Count), ("savedCount", 255));
            }

            var serializedPresetCount = Math.Min(255, file.Presets.Count);
            var selectedPresetIndex = serializedPresetCount == 0
                ? 0
                : Math.Min(file.SelectedPresetIndex, (byte)(serializedPresetCount - 1));
            ms.WriteByte(file.Version);
            ms.WriteByte((byte)serializedPresetCount);
            ms.WriteByte(file.Reserved);
            ms.WriteByte((byte)selectedPresetIndex);

            for (var i = 0; i < serializedPresetCount; i++)
            {
                WritePreset(ms, file.Presets[i]);
            }

            return ms.ToArray();
        }

        private static TpfPreset? ReadPreset(byte[] bytes, ref int offset, TmacTpfLayout.Record? nativeRecord)
        {
            var name = ReadUtf16String(bytes, ref offset, required: true);

            if (offset >= bytes.Length)
            {
                throw new EndOfStreamException("Unexpected end of data while reading MAC mode.");
            }

            var macMode = bytes[offset++];
            if (!IsSupportedMode(macMode))
            {
                throw new InvalidDataException($"Unsupported MAC mode: 0x{macMode:X2}");
            }

            var customMac = string.Empty;
            var customMacLength = ReadInt32(bytes, ref offset);
            if ((TpfMacMode)macMode == TpfMacMode.Custom)
            {
                if (customMacLength <= 0)
                {
                    throw new InvalidDataException("Custom mode preset has invalid custom MAC length.");
                }

                customMac = ReadUtf16String(bytes, ref offset, customMacLength);
            }
            else if (customMacLength != 0)
            {
                throw new InvalidDataException($"Unexpected custom MAC payload ({customMacLength} bytes) for non-custom preset.");
            }

            var preset = new TpfPreset
            {
                Name = name,
                MacMode = (TpfMacMode)macMode,
                CustomMac = customMac
            };

            if (nativeRecord is TmacTpfLayout.Record native)
            {
                preset.Ipv4 = ReadNativeIpv4(bytes, native);
                offset = native.Ipv4End;
            }
            else if (TryReadIpv4(bytes, ref offset, out var ipv4))
            {
                preset.Ipv4 = ipv4;
            }

            ValidatePreset(preset);
            return preset;
        }

        private static void ValidatePreset(TpfPreset preset)
        {
            if (preset.Name.Length > MaxPresetNameChars || HasControlCharacters(preset.Name))
            {
                throw new InvalidDataException("Preset name is invalid.");
            }

            if (preset.MacMode == TpfMacMode.Custom)
            {
                if (preset.CustomMac.Length > MaxCustomMacChars)
                {
                    throw new InvalidDataException("Custom MAC value is too long.");
                }

                var normalizedMac = (preset.CustomMac ?? string.Empty).Replace("-", string.Empty).Replace(":", string.Empty).Trim();
                if (!MacAddress.IsValidMac(normalizedMac.ToUpperInvariant()))
                {
                    throw new InvalidDataException("Custom MAC value is not valid.");
                }

                preset.CustomMac = string.Join("-", Enumerable.Range(0, 6).Select(i => normalizedMac.Substring(i * 2, 2).ToUpperInvariant()));
            }

            ValidateIpv4Settings(preset.Ipv4);
        }

        private static void ValidateIpv4Settings(TpfIpv4Settings? ipv4)
        {
            if (ipv4 is null || !ipv4.Enabled)
            {
                return;
            }

            ValidateIpv4Field(ipv4.Address, "IPv4 address", validateSubnetMask: false, required: ipv4.IsStatic);
            ValidateIpv4Field(ipv4.SubnetMask, "IPv4 subnet mask", validateSubnetMask: true, required: ipv4.IsStatic);
            ValidateIpv4Field(ipv4.DefaultGateway, "IPv4 default gateway", validateSubnetMask: false, required: ipv4.GatewayEnabled);
            ValidateIpv4Field(ipv4.PrimaryDnsServer, "IPv4 DNS server", validateSubnetMask: false, required: ipv4.DnsEnabled);
        }

        private static void ValidateIpv4Field(string value, string fieldName, bool validateSubnetMask, bool required)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (required)
                {
                    throw new InvalidDataException($"{fieldName} is required.");
                }

                return;
            }

            if (value.Length > MaxIpv4FieldChars || HasControlCharacters(value))
            {
                throw new InvalidDataException($"{fieldName} is invalid.");
            }

            var valid = validateSubnetMask
                ? IpAddressValidator.TryValidateIpv4SubnetMask(value, out _)
                : IpAddressValidator.TryValidateIpv4Address(value, out _);
            if (!valid)
            {
                throw new InvalidDataException($"{fieldName} is invalid.");
            }
        }

        private static bool HasControlCharacters(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static void WritePreset(Stream stream, TpfPreset preset)
        {
            if (preset is null)
            {
                throw new ArgumentNullException(nameof(preset));
            }

            WriteUtf16String(stream, preset.Name);
            WriteMacSettings(stream, preset);
            WriteIpv4(stream, preset.Ipv4);
        }

        private static void WriteMacSettings(Stream stream, TpfPreset preset)
        {
            stream.WriteByte((byte)preset.MacMode);

            if (preset.MacMode == TpfMacMode.Custom)
            {
                WriteInt32(stream, Utf16Le.GetByteCount(preset.CustomMac ?? string.Empty));
                WriteRawUtf16(stream, preset.CustomMac ?? string.Empty);
            }
            else
            {
                WriteInt32(stream, 0);
            }
        }

        private static TpfIpv4Settings? ReadNativeIpv4(byte[] bytes, TmacTpfLayout.Record record)
        {
            var offset = record.Ipv4Start;
            var enabled = bytes[offset++] != 0;
            var dhcp = bytes[offset++] != 0;
            if (!enabled)
            {
                return null;
            }

            if (!record.CanReadIpv4)
            {
                return dhcp ? new TpfIpv4Settings { Enabled = true } : null;
            }

            var ipv4 = new TpfIpv4Settings
            {
                Enabled = true,
                IsStatic = !dhcp
            };
            if (ReadUInt16(bytes, ref offset) == 1)
            {
                ipv4.Address = ReadUtf16String(bytes, ref offset, required: true);
                ipv4.SubnetMask = ReadUtf16String(bytes, ref offset, required: true);
            }

            ipv4.GatewayEnabled = ReadUInt16(bytes, ref offset) == 1;
            if (ipv4.GatewayEnabled)
            {
                ipv4.DefaultGateway = ReadUtf16String(bytes, ref offset, required: true);
                ipv4.GatewayMetric = ReadInt32(bytes, ref offset);
            }

            ipv4.DnsEnabled = ReadUInt16(bytes, ref offset) == 1;
            if (ipv4.DnsEnabled)
            {
                ipv4.PrimaryDnsServer = ReadUtf16String(bytes, ref offset, required: true);
            }

            return ipv4;
        }

        private static void WriteNativeIpv4(Stream stream, TpfIpv4Settings? ipv4)
        {
            ValidateIpv4Settings(ipv4);
            var enabled = ipv4?.Enabled == true;
            var isStatic = enabled && ipv4!.IsStatic;
            stream.WriteByte(enabled ? (byte)1 : (byte)0);
            stream.WriteByte(enabled && !isStatic ? (byte)1 : (byte)0);

            WriteUInt16(stream, isStatic ? (ushort)1 : ushort.MaxValue);
            if (isStatic)
            {
                WriteUtf16String(stream, ipv4!.Address);
                WriteUtf16String(stream, ipv4.SubnetMask);
            }

            var hasGateway = isStatic && ipv4!.GatewayEnabled;
            WriteUInt16(stream, hasGateway ? (ushort)1 : ushort.MaxValue);
            if (hasGateway)
            {
                WriteUtf16String(stream, ipv4!.DefaultGateway);
                WriteInt32(stream, ipv4.GatewayMetric);
            }

            var hasDns = enabled && ipv4!.DnsEnabled;
            WriteUInt16(stream, hasDns ? (ushort)1 : ushort.MaxValue);
            if (hasDns)
            {
                WriteUtf16String(stream, ipv4!.PrimaryDnsServer);
            }
        }

        private static bool TryReadIpv4(byte[] bytes, ref int offset, out TpfIpv4Settings? ipv4)
        {
            ipv4 = null;
            if (offset + 2 > bytes.Length)
            {
                return false;
            }

            var start = offset;
            var include = ReadUInt16(bytes, ref offset);
            if (include == 0)
            {
                return true;
            }

            if (include != 1)
            {
                offset = start;
                return false;
            }

            if (offset + 2 > bytes.Length)
            {
                offset = start;
                return false;
            }

            var staticFlag = ReadUInt16(bytes, ref offset);
            if (staticFlag != 0 && staticFlag != 1)
            {
                offset = start;
                return false;
            }

            var address = ReadUtf16String(bytes, ref offset, required: false);
            var subnetMask = ReadUtf16String(bytes, ref offset, required: false);

            var gatewayEnabled = ReadUInt16(bytes, ref offset);
            if (gatewayEnabled != 0 && gatewayEnabled != 1)
            {
                offset = start;
                return false;
            }

            var gateway = string.Empty;
            if (gatewayEnabled == 1)
            {
                gateway = ReadUtf16String(bytes, ref offset, required: false);
            }

            var metric = ReadInt32(bytes, ref offset);
            var dnsEnabled = ReadUInt16(bytes, ref offset);
            if (dnsEnabled != 0 && dnsEnabled != 1)
            {
                offset = start;
                return false;
            }

            var dns = string.Empty;
            if (dnsEnabled == 1)
            {
                dns = ReadUtf16String(bytes, ref offset, required: false);
            }

            ipv4 = new TpfIpv4Settings
            {
                Enabled = true,
                IsStatic = staticFlag == 1,
                Address = address,
                SubnetMask = subnetMask,
                GatewayEnabled = gatewayEnabled == 1,
                DefaultGateway = gateway,
                GatewayMetric = metric,
                DnsEnabled = dnsEnabled == 1,
                PrimaryDnsServer = dns
            };

            return true;
        }

        private static void WriteIpv4(Stream stream, TpfIpv4Settings? ipv4)
        {
            if (ipv4 is null || !ipv4.Enabled)
            {
                WriteUInt16(stream, 0);
                return;
            }

            WriteUInt16(stream, 1);
            WriteUInt16(stream, ipv4.IsStatic ? (ushort)1 : (ushort)0);
            WriteUtf16String(stream, ipv4.Address ?? string.Empty);
            WriteUtf16String(stream, ipv4.SubnetMask ?? string.Empty);
            WriteUInt16(stream, ipv4.GatewayEnabled ? (ushort)1 : (ushort)0);
            if (ipv4.GatewayEnabled)
            {
                WriteUtf16String(stream, ipv4.DefaultGateway ?? string.Empty);
            }

            WriteInt32(stream, ipv4.GatewayMetric);
            WriteUInt16(stream, ipv4.DnsEnabled ? (ushort)1 : (ushort)0);
            if (ipv4.DnsEnabled)
            {
                WriteUtf16String(stream, ipv4.PrimaryDnsServer ?? string.Empty);
            }
        }

        private static bool IsSupportedMode(byte mode) => mode == (byte)TpfMacMode.Excluded
                   || mode == (byte)TpfMacMode.Random
                   || mode == (byte)TpfMacMode.Original
                   || mode == (byte)TpfMacMode.Custom
                   || mode == (byte)TpfMacMode.RandomWith02;

        private static int FindNextPresetOffset(byte[] data, int searchStart)
        {
            var minimumBytesForPreset = 4 + 2 + 1 + 4;
            var maxStart = data.Length - minimumBytesForPreset;

            for (var candidate = Math.Max(searchStart, 4); candidate <= maxStart; candidate++)
            {
                var nameByteLength = ReadInt32At(data, candidate);
                if (nameByteLength <= 0 || (nameByteLength % 2) != 0)
                {
                    continue;
                }

                var nameStart = candidate + 4;
                var nameEnd = nameStart + nameByteLength;
                if (nameEnd + 5 > data.Length)
                {
                    continue;
                }

                if (!LooksMostlyUtf16LeText(data, nameStart, nameByteLength))
                {
                    continue;
                }

                return candidate;
            }

            return data.Length;
        }

        private static int ReadInt32At(byte[] data, int offset)
        {
            if (offset + 4 > data.Length)
            {
                return 0;
            }

            return data[offset]
                | (data[offset + 1] << 8)
                | (data[offset + 2] << 16)
                | (data[offset + 3] << 24);
        }

        private static bool LooksMostlyUtf16LeText(byte[] data, int offset, int byteLength)
        {
            if (byteLength < 2 || (byteLength % 2) != 0 || offset + byteLength > data.Length)
            {
                return false;
            }

            var chars = byteLength / 2;
            var plausible = 0;
            for (var i = 0; i < chars; i++)
            {
                var lo = data[offset + (i * 2)];
                var hi = data[offset + (i * 2) + 1];
                if (hi != 0x00)
                {
                    return false;
                }

                var c = (char)lo;
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.' || c == '(' || c == ')')
                {
                    plausible++;
                }
            }

            return plausible >= Math.Max(3, (chars * 3) / 4);
        }

        private static string ReadUtf16String(byte[] bytes, ref int offset, bool required)
        {
            var byteLength = ReadInt32(bytes, ref offset);
            return ReadUtf16String(bytes, ref offset, byteLength, required);
        }

        private static string ReadUtf16String(byte[] bytes, ref int offset, int byteLength, bool required = false)
        {
            if (byteLength < 0 || (byteLength % 2) != 0)
            {
                throw new InvalidDataException($"Invalid UTF-16 byte length: {byteLength}");
            }

            if (required && byteLength == 0)
            {
                throw new InvalidDataException("Required UTF-16 string payload was empty.");
            }

            if (offset + byteLength > bytes.Length)
            {
                throw new EndOfStreamException("Unexpected end of data while reading UTF-16 string.");
            }

            var value = Utf16Le.GetString(bytes, offset, byteLength);
            offset += byteLength;
            return value;
        }

        private static int ReadInt32(byte[] bytes, ref int offset)
        {
            if (offset + 4 > bytes.Length)
            {
                throw new EndOfStreamException("Unexpected end of data while reading Int32.");
            }

            var value = bytes[offset]
                        | (bytes[offset + 1] << 8)
                        | (bytes[offset + 2] << 16)
                        | (bytes[offset + 3] << 24);
            offset += 4;
            return value;
        }

        private static ushort ReadUInt16(byte[] bytes, ref int offset)
        {
            if (offset + 2 > bytes.Length)
            {
                throw new EndOfStreamException("Unexpected end of data while reading UInt16.");
            }

            var value = (ushort)(bytes[offset] | (bytes[offset + 1] << 8));
            offset += 2;
            return value;
        }

        private static void WriteInt32(Stream stream, int value)
        {
            stream.WriteByte((byte)(value & 0xFF));
            stream.WriteByte((byte)((value >> 8) & 0xFF));
            stream.WriteByte((byte)((value >> 16) & 0xFF));
            stream.WriteByte((byte)((value >> 24) & 0xFF));
        }

        private static void WriteUInt16(Stream stream, ushort value)
        {
            stream.WriteByte((byte)(value & 0xFF));
            stream.WriteByte((byte)((value >> 8) & 0xFF));
        }

        private static void WriteUtf16String(Stream stream, string value)
        {
            var safe = value ?? string.Empty;
            var bytes = Utf16Le.GetBytes(safe);
            WriteInt32(stream, bytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void WriteRawUtf16(Stream stream, string value)
        {
            var bytes = Utf16Le.GetBytes(value);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
