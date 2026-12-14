using System;
using System.Collections.Generic;
using System.Linq;

namespace Dzmac.Core
{
    /// <summary>How a random MAC address is made.</summary>
    internal enum RandomMacMode
    {
        /// <summary>Fully random, locally administered unicast (x2/x6/xA/xE first octet): accepted by most Wi-Fi drivers.</summary>
        LocallyAdministered,

        /// <summary>A random vendor prefix from the IEEE list, then random device bytes (TMAC's Random MAC Address).</summary>
        Vendor,

        /// <summary>The adapter's own factory vendor prefix with new device bytes, so it still looks like the same make.</summary>
        KeepVendor,

        /// <summary>A prefix registered to a named brand (Apple, Samsung, Intel, ...), so the device looks like that make.</summary>
        Brand,
    }

    /// <summary>Makes random MAC addresses. Every random byte comes from <see cref="SecureRandom"/>.</summary>
    internal static class MacGenerator
    {
        /// <summary>Common device makers whose prefixes make a believable address, with the IEEE names they register under.</summary>
        internal static readonly IReadOnlyDictionary<string, string[]> Brands = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["apple"] = new[] { "Apple, Inc." },
            ["samsung"] = new[] { "Samsung Electronics Co.,Ltd", "SAMSUNG ELECTRO-MECHANICS(THAILAND)" },
            ["intel"] = new[] { "Intel Corporate" },
            ["dell"] = new[] { "Dell Inc." },
            ["hp"] = new[] { "Hewlett Packard", "HP Inc." },
            ["lenovo"] = new[] { "LCFC(HeFei) Electronics Technology co., ltd", "Lenovo" },
            ["microsoft"] = new[] { "Microsoft Corporation" },
            ["google"] = new[] { "Google, Inc." },
            ["xiaomi"] = new[] { "Xiaomi Communications Co Ltd" },
            ["huawei"] = new[] { "HUAWEI TECHNOLOGIES CO.,LTD" },
            ["sony"] = new[] { "Sony Corporation", "Sony Interactive Entertainment Inc." },
            ["realtek"] = new[] { "REALTEK SEMICONDUCTOR CORP." },
            ["tp-link"] = new[] { "TP-LINK TECHNOLOGIES CO.,LTD.", "TP-LINK CORPORATION PTE. LTD." },
            ["asus"] = new[] { "ASUSTek COMPUTER INC." },
            ["nintendo"] = new[] { "Nintendo Co.,Ltd" },
        };

        public static bool TryParseMode(string? text, out RandomMacMode mode, out string? brand)
        {
            brand = null;
            mode = RandomMacMode.LocallyAdministered;
            var value = (text ?? "laa").Trim();
            if (value.StartsWith("brand:", StringComparison.OrdinalIgnoreCase))
            {
                brand = value.Substring(6).Trim();
                mode = RandomMacMode.Brand;
                return brand.Length > 0;
            }

            switch (value.ToLowerInvariant())
            {
                case "laa":
                case "local":
                case "private":
                    mode = RandomMacMode.LocallyAdministered;
                    return true;
                case "vendor":
                case "tmac":
                    mode = RandomMacMode.Vendor;
                    return true;
                case "keep-vendor":
                case "same-vendor":
                    mode = RandomMacMode.KeepVendor;
                    return true;
                default:
                    if (Brands.ContainsKey(value))
                    {
                        brand = value;
                        mode = RandomMacMode.Brand;
                        return true;
                    }

                    return false;
            }
        }

        /// <summary>A fully random locally administered unicast address.</summary>
        public static MacAddress LocallyAdministered()
        {
            var bytes = new byte[6];
            SecureRandom.Fill(bytes);
            bytes[0] = (byte)((bytes[0] & 0xFC) | 0x02);
            return new MacAddress(MacAddress.MacToString(bytes));
        }

        /// <summary>The given 6-hex-digit prefix with three random device bytes.</summary>
        public static MacAddress WithPrefix(string oui)
        {
            var normalized = oui.Replace("-", string.Empty).Replace(":", string.Empty).ToUpperInvariant();
            if (normalized.Length != 6)
            {
                throw new ArgumentException("A vendor prefix has six hex digits.", nameof(oui));
            }

            var device = new byte[3];
            SecureRandom.Fill(device);
            return new MacAddress(normalized + MacAddress.MacToString(device));
        }

        /// <summary>
        ///     Makes an address in the given mode. <paramref name="force02"/> replaces the first octet with 02 (TMAC's "Use
        ///     '02'"), which keeps Wi-Fi drivers that only accept locally administered addresses working.
        /// </summary>
        public static MacAddress Create(RandomMacMode mode, VendorList? vendors, MacAddress? factoryAddress = null, string? brand = null, bool force02 = false)
        {
            var address = mode switch
            {
                RandomMacMode.LocallyAdministered => LocallyAdministered(),
                RandomMacMode.KeepVendor => WithPrefix((factoryAddress ?? throw new DzmacException("The adapter's factory address is unknown, so its vendor cannot be kept.")).ToString().Substring(0, 6)),
                RandomMacMode.Vendor => WithPrefix(RequireVendors(vendors).GetRandom().Oui),
                RandomMacMode.Brand => WithPrefix(PickBrandPrefix(RequireVendors(vendors), brand ?? string.Empty)),
                _ => LocallyAdministered(),
            };

            return force02 ? address.WithFirstOctet02() : address;
        }

        internal static string PickBrandPrefix(VendorList vendors, string brand)
        {
            var names = Brands.TryGetValue(brand, out var registered) ? registered : new[] { brand };
            var candidates = vendors.GetDisplayList()
                .Where(v => v.Oui.Length == 6 && names.Any(name => v.VendorName.Trim().StartsWith(name, StringComparison.OrdinalIgnoreCase)))
                // Only universally administered unicast prefixes look like real hardware.
                .Where(v => (Convert.ToByte(v.Oui.Substring(0, 2), 16) & 0x03) == 0)
                .Select(v => v.Oui)
                .Distinct()
                .ToList();
            if (candidates.Count == 0)
            {
                throw new DzmacException($"No vendor prefix in the vendor list matches '{brand}'. Known brands: {string.Join(", ", Brands.Keys)}.");
            }

            return candidates[SecureRandom.Next(candidates.Count)];
        }

        private static VendorList RequireVendors(VendorList? vendors)
            => vendors is { IsEmpty: false } ? vendors : throw new DzmacException("The vendor list is empty. Run 'omac vendor update' or use Help > Update Vendors List.");
    }
}
