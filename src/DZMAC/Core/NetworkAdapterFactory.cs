using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace Dzmac.Core
{
    internal enum AdapterClassificationSource
    {
        Unknown = 0,
        MsftNetAdapter = 1,
        Win32PhysicalAdapter = 2,
        PnpPrefixHeuristic = 3
    }

    internal readonly struct AdapterClassification
    {
        public bool IsPhysical { get; }
        public AdapterClassificationSource Source { get; }
        public bool? IsWindowsConnection { get; }
        public uint? AdministrativeStatus { get; }

        public AdapterClassification(bool isPhysical, AdapterClassificationSource source,
            bool? isWindowsConnection = null, uint? administrativeStatus = null)
        {
            IsPhysical = isPhysical;
            Source = source;
            IsWindowsConnection = isWindowsConnection;
            AdministrativeStatus = administrativeStatus;
        }
    }

    internal static class AdapterClassificationResolver
    {
        public static IReadOnlyDictionary<string, AdapterClassification> BuildByConfigIdMap(IReadOnlyDictionary<string, string> pnpByConfigId)
        {
            var map = new Dictionary<string, AdapterClassification>(StringComparer.OrdinalIgnoreCase);
            BuildFromMsftNetAdapter(map);
            BuildFromWin32PhysicalAdapter(map);
            BuildFromPnpPrefixes(map, pnpByConfigId);
            return map;
        }

        private static void BuildFromMsftNetAdapter(IDictionary<string, AdapterClassification> map)
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\StandardCimv2");
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(
                    scope,
                    new ObjectQuery("SELECT InterfaceGuid, HardwareInterface, Hidden, InterfaceAdminStatus, InterfaceOperationalStatus FROM MSFT_NetAdapter WHERE InterfaceGuid IS NOT NULL"));
                foreach (var adapter in searcher.Get().Cast<ManagementObject>())
                {
                    var guid = adapter["InterfaceGuid"] as string;
                    if (string.IsNullOrWhiteSpace(guid) || map.ContainsKey(guid!))
                    {
                        continue;
                    }

                    var hardwareInterface = adapter["HardwareInterface"];
                    if (hardwareInterface is bool isPhysical)
                    {
                        var status = adapter["InterfaceOperationalStatus"] as uint?;
                        var visible = adapter["Hidden"] is bool hidden
                            ? !hidden && status != (uint)OperationalStatus.NotPresent
                            : (bool?)null;
                        map[guid!] = new AdapterClassification(isPhysical, AdapterClassificationSource.MsftNetAdapter,
                            visible, adapter["InterfaceAdminStatus"] as uint?);
                    }
                }
            }
            catch (ManagementException ex)
            {
                Diagnostics.Warning("adapter_discovery_msft_provider_unavailable", ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                Diagnostics.Warning("adapter_discovery_msft_provider_access_denied", ex.Message);
            }
        }

        private static void BuildFromWin32PhysicalAdapter(IDictionary<string, AdapterClassification> map)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT GUID, PhysicalAdapter FROM Win32_NetworkAdapter WHERE GUID IS NOT NULL AND PhysicalAdapter IS NOT NULL");
                foreach (var adapter in searcher.Get().Cast<ManagementObject>())
                {
                    var guid = adapter["GUID"] as string;
                    if (string.IsNullOrWhiteSpace(guid) || map.ContainsKey(guid!))
                    {
                        continue;
                    }

                    var physicalAdapter = adapter["PhysicalAdapter"];
                    if (physicalAdapter is bool isPhysical)
                    {
                        map[guid!] = new AdapterClassification(isPhysical, AdapterClassificationSource.Win32PhysicalAdapter);
                    }
                }
            }
            catch (ManagementException ex)
            {
                Diagnostics.Warning("adapter_discovery_win32_physical_flag_failed", ex.Message);
            }
        }

        private static void BuildFromPnpPrefixes(IDictionary<string, AdapterClassification> map, IReadOnlyDictionary<string, string> pnpByConfigId)
        {
            foreach (var pair in pnpByConfigId)
            {
                if (map.ContainsKey(pair.Key))
                {
                    continue;
                }

                map[pair.Key] = new AdapterClassification(
                    NetworkAdapterFactory.IsLikelyPhysicalAdapter(pair.Value),
                    AdapterClassificationSource.PnpPrefixHeuristic);
            }
        }
    }

    /// <summary>
    ///     Adapter data collection class
    /// </summary>
    internal static class NetworkAdapterFactory
    {
        private static readonly string[] PhysicalBusPrefixes = { "PCI\\", "USB\\", "ACPI\\" };

        /// <summary>
        ///     Writes the dashed original-address record for every Windows connection that lacks one, from its live
        ///     address. TMAC does this whenever a command names a connection and when its main window opens.
        ///     Disabled connections have no live address and are skipped, as in TMAC.
        /// </summary>
        public static int RecordMissingOriginalAddresses()
        {
            try
            {
                return RecordMissingOriginalAddresses(GetNetworkAdapters(windowsConnectionsOnly: true), adapter => adapter.RecordOriginalAddressIfAbsent());
            }
            catch (Exception ex)
            {
                Diagnostics.Warning("original_record_failed", ex.Message);
                return 0;
            }
        }

        internal static int RecordMissingOriginalAddresses(IEnumerable<NetworkAdapter> adapters, Func<NetworkAdapter, bool> record)
        {
            var written = 0;
            foreach (var adapter in adapters)
            {
                using (adapter)
                {
                    try
                    {
                        if (record(adapter))
                        {
                            written++;
                        }
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Warning("original_record_failed", ex.Message, ("adapter", adapter.Name));
                    }
                }
            }

            return written;
        }

        /// <summary>
        ///     Collect all network adapters. Returns empty list if it cannot gather data.
        /// </summary>
        /// <param name="vendorManager">Proide this parameter if there is a need to query vendor name from registry MAC value</param>
        /// <returns>Instances of <see cref="NetworkAdapter"/>.</returns>
        public static IEnumerable<NetworkAdapter> GetNetworkAdapters(VendorList? vendorManager = null, bool physicalOnly = false,
            bool windowsConnectionsOnly = false, bool includeIpOnly = false, bool includeDisabled = false, Guid? onlyId = null)
        {
            Diagnostics.Info("adapter_discovery_started", ("vendorManagerProvided", vendorManager is not null));
            var networkInterfaces = GetAll();
            if (includeDisabled || (windowsConnectionsOnly && !physicalOnly))
            {
                var listedIds = new HashSet<Guid>();
                foreach (var networkInterface in networkInterfaces)
                {
                    if (Guid.TryParse(networkInterface.Id, out var id))
                        listedIds.Add(id);
                }
                var missing = KernelDebugNetworkInterface.FindMissing(listedIds)
                    .Where(row => row.IsDisabledDevice || (windowsConnectionsOnly && !physicalOnly));
                networkInterfaces = networkInterfaces.Concat(missing).ToArray();
            }
            // Revalidating a single desktop action must not read addresses or IP properties of unrelated interfaces.
            if (onlyId is Guid target)
                networkInterfaces = networkInterfaces.Where(nic => Guid.TryParse(nic.Id, out var id) && id == target).ToArray();

            var hardwareIdsByConfigId = GetPnpDeviceIdsByConfigId();
            var classificationByConfigId = AdapterClassificationResolver.BuildByConfigIdMap(hardwareIdsByConfigId);
            Diagnostics.Debug("adapter_discovery_raw_count", ("totalDiscovered", networkInterfaces.Length));
            var allAdapters = networkInterfaces
                .Select(networkInterface => new
                {
                    Interface = networkInterface,
                    IpOnly = includeIpOnly && NetworkAdapter.IsIpOnly(networkInterface),
                    HasValidMac = MacAddress.IsValidMac(networkInterface.GetPhysicalAddress().GetAddressBytes()),
                    HardwareId = ResolveHardwareId(networkInterface.Id, hardwareIdsByConfigId),
                    Classification = ResolveClassification(networkInterface.Id, classificationByConfigId, hardwareIdsByConfigId)
                })
                .ToList();

            var hasWindowsInventory = classificationByConfigId.Values.Any(adapter => adapter.IsWindowsConnection.HasValue);
            // Keep IP-only interfaces after the regular list so its adapter numbers stay stable.
            var filtered = allAdapters.Where(adapter =>
            {
                if (adapter.Interface is KernelDebugNetworkInterface { IsDisabledDevice: true }) return true;
                if (adapter.IpOnly) return !physicalOnly;
                var knownHardware = adapter.HasValidMac || adapter.Classification.IsPhysical;
                if (!windowsConnectionsOnly)
                {
                    return knownHardware;
                }

                if (adapter.Interface is KernelDebugNetworkInterface || adapter.Interface.OperationalStatus == OperationalStatus.NotPresent
                    && IsKernelDebuggingConnection(adapter.Interface.Id))
                {
                    return true;
                }

                return hasWindowsInventory ? adapter.Classification.IsWindowsConnection == true : knownHardware;
            }).OrderBy(adapter => adapter.IpOnly).ThenByDescending(adapter => adapter.Interface.Name).ToList();
            var includedIds = new HashSet<string>(filtered.Select(adapter => adapter.Interface.Id), StringComparer.OrdinalIgnoreCase);

            var ignored = allAdapters.Select(adapter => adapter.Interface)
                .Where(item => !includedIds.Contains(item.Id))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Diagnostics.Info(
                "adapter_discovery_inventory",
                ("allAdapters", string.Join(", ", allAdapters.Select(a => $"{a.Interface.Name}[{a.Interface.Id}]"))),
                ("ignoredAdapters", string.Join(", ", ignored.Select(a => $"{a.Name}[{a.Id}]"))),
                ("ignoredCount", ignored.Count));

            if (!filtered.Any())
            {
                Diagnostics.Warning("adapter_discovery_completed", "No compatible adapters were found.", ("totalDiscovered", networkInterfaces.Length), ("usableAdapters", 0));
                return Array.Empty<NetworkAdapter>();
            }

            Diagnostics.Info("adapter_discovery_completed", ("totalDiscovered", networkInterfaces.Length), ("usableAdapters", filtered.Count));
            var classified = filtered.Select(adapter => new
            {
                adapter.Interface,
                adapter.Classification,
                Physical = adapter.Interface is KernelDebugNetworkInterface { IsDisabledDevice: true } row
                    ? IsDisabledPhysical(adapter.Classification, row.Instance)
                    : adapter.Classification.IsPhysical
            });
            return classified.Where(adapter => !physicalOnly || adapter.Physical)
                .Select(adapter => new NetworkAdapter(adapter.Interface, vendorManager, adapter.Physical)
                {
                    AdministrativeStatus = adapter.Interface is KernelDebugNetworkInterface missing
                        ? missing.AdministrativeStatus : adapter.Classification.AdministrativeStatus,
                });
        }

        // Prefer Windows' classification. When disabling removes the WMI row, use the present device's bus.
        internal static bool IsDisabledPhysical(AdapterClassification classification, string instance)
            => classification.Source is AdapterClassificationSource.MsftNetAdapter or AdapterClassificationSource.Win32PhysicalAdapter
                ? classification.IsPhysical : IsLikelyPhysicalAdapter(instance);

        private static bool IsKernelDebuggingConnection(string adapterId)
        {
            if (!Guid.TryParse(adapterId, out var guid))
            {
                return false;
            }

            const string networkClass = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
            try
            {
                using var connection = Registry.LocalMachine.OpenSubKey($@"{networkClass}\{guid:B}\Connection");
                return connection?.GetValue("PnpInstanceId") is string instance
                    && instance.StartsWith(@"ROOT\KDNIC\", StringComparison.OrdinalIgnoreCase);
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (System.Security.SecurityException)
            {
                return false;
            }
        }

        /// <summary>
        /// Returns true when PNP device id suggests that adapter is backed by a physical bus.
        /// </summary>
        public static bool IsLikelyPhysicalAdapter(string? pnpDeviceId)
        {
            if (string.IsNullOrWhiteSpace(pnpDeviceId))
            {
                return false;
            }

            return PhysicalBusPrefixes.Any(prefix => pnpDeviceId!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private static NetworkInterface[] GetAll()
        {
            var networkInterfaces = Array.Empty<NetworkInterface>();

            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces();
                if (interfaces is not null)
                {
                    networkInterfaces = interfaces;
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Error("adapter_discovery_failed", ex, "Failed to enumerate network adapters.");
            }
            return networkInterfaces;
        }

        private static Dictionary<string, string> GetPnpDeviceIdsByConfigId()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT GUID,PNPDeviceID FROM Win32_NetworkAdapter WHERE GUID IS NOT NULL AND PNPDeviceID IS NOT NULL");
                foreach (var adapter in searcher.Get().Cast<ManagementObject>())
                {
                    var guid = adapter["GUID"] as string;
                    var pnpDeviceId = adapter["PNPDeviceID"] as string;

                    if (!string.IsNullOrWhiteSpace(guid) && !string.IsNullOrWhiteSpace(pnpDeviceId))
                    {
                        map[guid!] = pnpDeviceId!;
                    }
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Warning("adapter_discovery_pnp_map_failed", ex.Message);
            }

            return map;
        }

        private static string? ResolveHardwareId(string configId, IReadOnlyDictionary<string, string> hardwareIdsByConfigId)
        {
            if (hardwareIdsByConfigId.TryGetValue(configId, out var hardwareId))
            {
                return hardwareId;
            }

            return null;
        }

        private static AdapterClassification ResolveClassification(
            string configId,
            IReadOnlyDictionary<string, AdapterClassification> classificationByConfigId,
            IReadOnlyDictionary<string, string> hardwareIdsByConfigId)
        {
            if (classificationByConfigId.TryGetValue(configId, out var classification))
            {
                return classification;
            }

            return new AdapterClassification(
                IsLikelyPhysicalAdapter(ResolveHardwareId(configId, hardwareIdsByConfigId)),
                AdapterClassificationSource.PnpPrefixHeuristic);
        }
    }
}
