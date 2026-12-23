using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dzmac.Core.Automation
{
    /// <summary>The adapter class registry as the hotspot code sees it (replaceable in tests).</summary>
    internal interface IClassKeyStore
    {
        IEnumerable<string> SubKeys();

        string? GetString(string subKey, string name);

        void SetString(string subKey, string name, string value);

        void Delete(string subKey, string name);
    }

    internal sealed class RegistryClassKeyStore : IClassKeyStore
    {
        private const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}";

        public IEnumerable<string> SubKeys()
        {
            using var root = Registry.LocalMachine.OpenSubKey(ClassKey);
            return (root?.GetSubKeyNames() ?? Array.Empty<string>()).Where(name => Regex.IsMatch(name, @"^\d{4}$")).ToList();
        }

        public string? GetString(string subKey, string name)
        {
            using var key = Registry.LocalMachine.OpenSubKey(ClassKey + "\\" + subKey);
            return key?.GetValue(name) as string;
        }

        public void SetString(string subKey, string name, string value)
        {
            using var key = Registry.LocalMachine.OpenSubKey(ClassKey + "\\" + subKey, writable: true)
                ?? throw new AppException("The adapter's registry key could not be opened.");
            key.SetValue(name, value, RegistryValueKind.String);
        }

        public void Delete(string subKey, string name)
        {
            using var key = Registry.LocalMachine.OpenSubKey(ClassKey + "\\" + subKey, writable: true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    /// <summary>
    ///     Gives the Wi-Fi Direct virtual adapters that carry Mobile Hotspot the same address as the Wi-Fi adapter. After
    ///     a Wi-Fi address change some drivers leave the hotspot with its old derived address and clients cannot join.
    ///     This is a best-effort registry change: Windows recreates the virtual adapter when the hotspot restarts, and
    ///     not every driver honours the override.
    /// </summary>
    internal static class HotspotSync
    {
        private static readonly Regex VirtualAdapter = new Regex(@"Wi-Fi Direct Virtual Adapter|Hosted Network Virtual Adapter",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal sealed class Found
        {
            public string SubKey { get; set; } = string.Empty;

            public string Description { get; set; } = string.Empty;

            public string? Override { get; set; }
        }

        public static IReadOnlyList<Found> Find(IClassKeyStore store)
            => store.SubKeys()
                .Select(sub => new Found { SubKey = sub, Description = store.GetString(sub, "DriverDesc") ?? string.Empty, Override = store.GetString(sub, "NetworkAddress") })
                .Where(found => VirtualAdapter.IsMatch(found.Description))
                .ToList();

        // Some drivers (Intel BE201 on Windows 11) run the hotspot on an adapter of their own. It shares the Wi-Fi
        // adapter's registry key, so there is nothing separate to write even while the hotspot is on.
        internal static string NotFoundMessage(string hotspotState) => hotspotState == "on"
            ? "Mobile Hotspot is on, but this Wi-Fi driver runs it on its own adapter instead of a Windows virtual adapter. OpenMAC can't set a separate address for it."
            : "No Wi-Fi Direct virtual adapter was found. Turn Mobile Hotspot on, then run this again to see whether this Wi-Fi driver uses one.";

        /// <summary>Writes <paramref name="address"/> as the override of every hotspot virtual adapter; returns what was written.</summary>
        public static IReadOnlyList<Found> Sync(IClassKeyStore store, MacAddress address)
        {
            var found = Find(store);
            foreach (var adapter in found)
            {
                store.SetString(adapter.SubKey, "NetworkAddress", address.ToString());
                adapter.Override = address.ToString();
            }

            return found;
        }

        /// <summary>Removes the overrides OpenMAC wrote.</summary>
        public static IReadOnlyList<Found> Unsync(IClassKeyStore store)
        {
            var found = Find(store).Where(f => f.Override != null).ToList();
            foreach (var adapter in found)
            {
                store.Delete(adapter.SubKey, "NetworkAddress");
            }

            return found;
        }
    }
}
