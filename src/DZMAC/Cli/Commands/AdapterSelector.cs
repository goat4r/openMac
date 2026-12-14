using System;
using System.Collections.Generic;
using System.Linq;
using Dzmac.Core;

namespace Dzmac.Cli.Commands
{
    /// <summary>Finds the adapter a command names.</summary>
    internal static class AdapterSelector
    {
        public static IReadOnlyList<NetworkAdapter> All(VendorList? vendors = null, bool includeIpOnly = false)
            => NetworkAdapterFactory.GetNetworkAdapters(vendors, includeIpOnly: includeIpOnly, includeDisabled: true).ToList();

        /// <summary>
        ///     Accepts, in this order: the list number from <c>omac list</c> (1, 2, ...), the connection name, the device
        ///     description, the config GUID, the current or original MAC address, and finally a unique start of the
        ///     connection name ("Wi" for "Wi-Fi"). The other adapters are disposed.
        /// </summary>
        public static NetworkAdapter Resolve(string query, VendorList? vendors = null, bool inspect = false, bool allowDisabled = false)
        {
            var adapters = All(vendors, includeIpOnly: true);
            var match = Find(adapters, query, out var error);
            foreach (var adapter in adapters.Where(a => !ReferenceEquals(a, match)))
            {
                adapter.Dispose();
            }

            if (match?.IsDisabledDevice == true && !allowDisabled)
            {
                match.Dispose();
                throw new UsageException("Enable this disabled device before using the command.");
            }
            if (match != null && !inspect && match.InspectionOnly)
            {
                match.Dispose();
                throw new UsageException("This IP-only interface supports inspection only.");
            }
            return match ?? throw new AdapterNotFoundException(error);
        }

        internal static NetworkAdapter? Find(IReadOnlyList<NetworkAdapter> adapters, string query, out string error)
        {
            error = string.Empty;
            var text = (query ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                error = "No network connection was named.";
                return null;
            }

            if (int.TryParse(text.TrimStart('#'), out var number) && number >= 1 && number <= adapters.Count && !adapters.Any(a => a.Name == text))
            {
                return adapters[number - 1];
            }

            var exact = adapters.FirstOrDefault(a => string.Equals(a.Name, text, StringComparison.OrdinalIgnoreCase))
                ?? adapters.FirstOrDefault(a => string.Equals(a.DeviceDescription, text, StringComparison.OrdinalIgnoreCase))
                ?? adapters.FirstOrDefault(a => Guid.TryParse(text, out var id) && Guid.TryParse(a.ConfigId, out var own) && id == own);
            if (exact is not null)
            {
                return exact;
            }

            var hex = text.Replace("-", string.Empty).Replace(":", string.Empty);
            if (MacAddress.IsValidMac(hex))
            {
                var byMac = adapters.FirstOrDefault(a => string.Equals(a.GetLiveLinkAddress()?.ToString(), hex, StringComparison.OrdinalIgnoreCase)
                                                       || string.Equals(a.OriginalMacAddress.ToString(), hex, StringComparison.OrdinalIgnoreCase));
                if (byMac is not null)
                {
                    return byMac;
                }
            }

            var prefix = adapters.Where(a => a.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (prefix.Count == 1)
            {
                return prefix[0];
            }

            error = prefix.Count > 1
                ? $"'{text}' matches more than one network connection: {string.Join(", ", prefix.Select(a => a.Name))}. Use the full name."
                : $"No network connection is named '{text}'. Run 'omac list' to see the names.";
            return null;
        }
    }

    internal sealed class AdapterNotFoundException : Exception
    {
        public AdapterNotFoundException(string message) : base(message)
        {
        }
    }
}
