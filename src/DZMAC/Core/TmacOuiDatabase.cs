using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Dzmac.Core
{
    internal static class TmacOuiDatabase
    {
        private const int HeaderLength = 13;
        private const int MinimumRecordLength = 18;
        private const int MaximumFileLength = 16 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public static string InstalledPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Technitium", "TMACv6.0", "oui.db");

        /// <summary>
        ///     Every record as TMAC lists it in the vendor box: file order, names and addresses untrimmed, duplicates and
        ///     empty names kept (VM, December 6: 21362 entries from the factory oui.db, "Co.,Ltd.   (Address:").
        /// </summary>
        public static List<Vendor> ReadDisplayList(string path)
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (stream.Length < HeaderLength || stream.Length > MaximumFileLength || reader.ReadByte() != 1)
            {
                throw new InvalidDataException("Unsupported TMAC vendor database.");
            }

            _ = reader.ReadDouble();
            var count = reader.ReadInt32();
            if (count < 0 || count > (stream.Length - HeaderLength) / MinimumRecordLength)
            {
                throw new InvalidDataException("Invalid TMAC vendor record count.");
            }

            var records = new List<Vendor>(count);
            for (var index = 0; index < count; index++)
            {
                _ = reader.ReadUInt32();
                var display = ReadField(reader);
                var vendorName = ReadField(reader);
                var postalAddress = ReadField(reader);
                records.Add(new Vendor(display.Replace("-", string.Empty).ToUpperInvariant(), vendorName,
                    string.IsNullOrEmpty(postalAddress) ? null : postalAddress));
            }

            return records;
        }


        public static List<Vendor> Read(string path, out DateTimeOffset? lastModified)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < HeaderLength || stream.Length > MaximumFileLength)
            {
                throw new InvalidDataException("Invalid TMAC vendor database length.");
            }

            using var reader = new BinaryReader(stream);
            if (reader.ReadByte() != 1)
            {
                throw new InvalidDataException("Unsupported TMAC vendor database version.");
            }

            var date = reader.ReadDouble();
            var count = reader.ReadInt32();
            if (count < 0 || count > (stream.Length - HeaderLength) / MinimumRecordLength)
            {
                throw new InvalidDataException("Invalid TMAC vendor record count.");
            }

            var records = new List<Vendor>(count);
            var prefixes = new HashSet<uint>();
            for (var index = 0; index < count; index++)
            {
                var key = reader.ReadUInt32();
                var display = ReadField(reader);
                var vendorName = VendorList.NormalizeVendorName(ReadField(reader));
                var postalAddress = VendorList.NormalizePostalAddress(ReadField(reader));

                if (display.Length != 8 || display[2] != '-' || display[5] != '-')
                {
                    throw new InvalidDataException("Invalid TMAC vendor prefix format.");
                }

                var hex = display.Replace("-", string.Empty);
                if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var prefix))
                {
                    throw new InvalidDataException("Invalid TMAC vendor prefix.");
                }

                // TMAC sign-extends some keys produced from 16-bit hex literals.
                var matchesSignedKey = prefix >= 0x8000 && prefix <= 0xffff && key == (0xffff0000 | prefix);
                if (key != prefix && !matchesSignedKey)
                {
                    throw new InvalidDataException("TMAC vendor key and prefix disagree.");
                }

                if (!string.IsNullOrWhiteSpace(vendorName) && prefixes.Add(prefix))
                {
                    records.Add(new Vendor(hex.ToUpperInvariant(), vendorName, postalAddress));
                }
            }

            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException("Unexpected data at the end of the TMAC vendor database.");
            }

            lastModified = DecodeTimestamp(date);
            return records;
        }

        private static DateTimeOffset? DecodeTimestamp(double value)
        {
            try
            {
                var date = new DateTimeOffset(DateTime.FromOADate(value), TimeSpan.Zero);
                return value > 0 && date <= DateTimeOffset.UtcNow ? date : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public static void Write(string path, IReadOnlyList<Vendor> records, DateTimeOffset? lastModified = null)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)1);
            writer.Write(lastModified?.UtcDateTime.ToOADate() ?? 0d);
            writer.Write(records.Count);

            foreach (var record in records)
            {
                var hex = record.Oui;
                if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var prefix))
                {
                    throw new InvalidDataException("Invalid TMAC vendor prefix.");
                }

                var key = prefix >= 0x8000 && prefix <= 0xffff ? 0xffff0000u | prefix : prefix;
                writer.Write(key);
                WriteField(writer, hex.Insert(4, "-").Insert(2, "-"));
                WriteField(writer, record.VendorName);
                WriteField(writer, record.PostalAddress ?? string.Empty);
                if (stream.Position > MaximumFileLength)
                {
                    throw new InvalidDataException("TMAC vendor database exceeds its size limit.");
                }
            }
        }

        private static void WriteField(BinaryWriter writer, string value)
        {
            var bytes = Utf8.GetBytes(value);
            if (bytes.Length > ushort.MaxValue)
            {
                throw new InvalidDataException("TMAC vendor text field exceeds its size limit.");
            }

            writer.Write((ushort)bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadField(BinaryReader reader)
        {
            var length = reader.ReadUInt16();
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
            {
                throw new EndOfStreamException("Incomplete TMAC vendor text field.");
            }

            return Utf8.GetString(bytes);
        }
    }
}
