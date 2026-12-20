using System;
using System.Collections.Generic;
using System.Diagnostics;
using BrightIdeasSoftware;
using BrightIdeasSoftware.Implementation;
using Dzmac.Core;

namespace Dzmac.DTO
{
    /// <summary>
    ///     A DTO for dzmac datagrid which includes all adapter information.
    /// </summary>
    [DebuggerDisplay("{" + nameof(GetDebuggerDisplay) + "(),nq}")]
    internal class NetworkConnection : IDisposable
    {
        [OLVIgnore]
        public bool Enabled
        {
            get => _enabled;
            set => _ = TrySetEnabled(value);
        }

        [OLVColumn("Network Connections", DisplayIndex = 0)]
        public string ConnectionName => Name;

        [OLVColumn("Changed", DisplayIndex = 1)]
        public string Changed => _hasMacChanged ? "Yes" : "No";

        [OLVColumn("MAC Address", DisplayIndex = 2)]
        public string MacAddress => ActiveMac;

        [OLVColumn("Link Status", DisplayIndex = 3)]
        public string LinkStatus => LinkStatusOverride ?? _linkStatus;

        /// <summary>TMAC writes operation texts into the row's Link Status cell (SubItems(3)) until the next refresh.</summary>
        [OLVIgnore]
        public string? LinkStatusOverride { get; set; }

        private readonly string _linkStatus;

        [OLVColumn("Speed", DisplayIndex = 4)]
        public string Speed => TrafficDisplay.FormatBitRate(_adapter.Speed);

        internal string RuleSummary { get; set; } = string.Empty;
        internal string RuleToolTip { get; set; } = string.Empty;
        internal MacAddress? ObservedMac { get; }
        internal string Name { get; }
        internal string Device { get; }
        internal string DeviceManufacturer { get; }
        internal string ConfigId { get; }
        internal string HardwareId { get; }
        internal bool IsDhcpEnabled { get; }
        internal string IPv4Status { get; }
        internal string IPv6Status { get; }
        internal string OriginalMac { get; }
        internal string? OriginalVendorDetails { get; }
        internal string ActiveMac { get; }
        internal string? ActiveVendor { get; }
        internal string? ActiveVendorDetails { get; }
        internal IReadOnlyList<AdapterIpv4Address> Ipv4Addresses { get; }
        internal IReadOnlyList<AdapterIpv6Address> Ipv6Addresses { get; }
        internal IReadOnlyList<string> Ipv4Gateways { get; }
        internal IReadOnlyList<string> Ipv6Gateways { get; }
        internal IReadOnlyList<string> Ipv4DnsServers { get; }
        internal IReadOnlyList<string> Ipv6DnsServers { get; }

        internal string DisplayMac { get; }
        internal bool CanConfigure => _adapter.CanConfigure;
        internal bool CanToggle => CanConfigure || _adapter.IsDisabledDevice;
        internal bool DisplayChecked => _adapter.InventoryInterface?.DeviceStarted ?? Enabled;

        internal NetworkAdapter Adapter => _adapter;

        private readonly NetworkAdapter _adapter;
        private readonly AdapterAdminService _adminService;
        private readonly bool _hasMacChanged;
        private bool _enabled;
        private bool _disposedValue;

        public NetworkConnection(NetworkAdapter adapter, AdapterAdminService adminService)
        {
            _adapter = adapter;
            _adminService = adminService;
            Name = adapter.Name;
            Device = adapter.DeviceDescription;
            DeviceManufacturer = adapter.DeviceManufacturer;
            ConfigId = adapter.ConfigId;
            _enabled = adapter.AdministrativeStatus is uint status ? status == 1 : adapter.Enabled;
            HardwareId = adapter.HardwareId;
            IsDhcpEnabled = adapter.IsDhcpEnabled;
            IPv4Status = adapter.IsIPv4Enabled ? "Enabled" : "Disabled";
            IPv6Status = adapter.IsIPv6Enabled ? "Enabled" : "Disabled";
            _linkStatus = adapter.LinkStatus;
            OriginalMac = adapter.OriginalMacAddress.ToString(Core.MacAddress.MacDelimiter.Dash);
            var displayVendor = adapter.HasPhysicalAddress ? adapter.OriginalVendorRecord : adapter.LookupVendor(adapter.OriginalMacAddress);
            OriginalVendorDetails = displayVendor?.Details;
            // TMAC reads the address the adapter is using; an override the driver has not applied shows as "Inactive".
            var observed = adapter.ReadObservedMacAddress();
            ObservedMac = observed;
            var active = observed ?? adapter.ActiveMacAddress ?? adapter.OriginalMacAddress;
            _hasMacChanged = observed is null ? adapter.Changed : !observed.Equals(adapter.OriginalMacAddress);
            var activeVendor = _hasMacChanged ? adapter.LookupVendor(active, allowWildcard: true) : displayVendor;
            ActiveVendor = activeVendor?.VendorName;
            ActiveVendorDetails = activeVendor?.Details;
            ActiveMac = active.ToString(Core.MacAddress.MacDelimiter.Dash);
            DisplayMac = FormatObservedMac(observed, adapter.OriginalMacAddress, adapter.ActiveMacAddress);
            if (adapter.InspectionOnly)
            {
                OriginalMac = ActiveMac = DisplayMac = "IP only";
                OriginalVendorDetails = ActiveVendor = ActiveVendorDetails = null;
                _hasMacChanged = false;
            }
            else if (adapter.InventoryInterface?.IsDisabledDevice == true)
            {
                // TMAC for a disabled connection: Active MAC Address "<Network Connection Disabled>" with no vendor line,
                // and the list shows the original address (VM, December 6).
                DisplayMac = "<Network Connection Disabled>";
                ActiveVendorDetails = string.Empty;
                ActiveMac = adapter.OriginalMacAddress.ToString(Core.MacAddress.MacDelimiter.Dash);
                _hasMacChanged = false;
            }
            Ipv4Addresses = adapter.GetIpv4Addresses();
            Ipv6Addresses = adapter.GetIpv6Addresses();
            Ipv4Gateways = adapter.GetIpv4Gateways();
            Ipv6Gateways = adapter.GetIpv6Gateways();
            Ipv4DnsServers = adapter.GetIpv4DnsServers();
            Ipv6DnsServers = adapter.GetIpv6DnsServers();
        }

        private static string FormatObservedMac(MacAddress? observed, MacAddress original, MacAddress? configured)
        {
            if (observed is null)
            {
                var fallback = configured ?? original;
                return $"{fallback.ToString(Core.MacAddress.MacDelimiter.Dash)} ({(configured is null ? "Original" : "Changed")})";
            }

            var activeText = observed.ToString(Core.MacAddress.MacDelimiter.Dash);
            if (configured is not null && !configured.Equals(observed))
            {
                return $"{activeText} (Inactive: {configured.ToString(Core.MacAddress.MacDelimiter.Dash)})";
            }

            return $"{activeText} ({(observed.Equals(original) ? "Original" : "Changed")})";
        }

        internal MacAddress GetRandom(string oui) => Core.MacAddress.GetNewMac(oui);

        internal AdapterAdminResult TrySetEnabled(bool shouldEnable)
        {
            if (!CanToggle)
                return AdapterAdminResult.Failed(AdapterAdminResultCode.InvalidArgument, "This adapter is not present.");
            if (_enabled == shouldEnable)
            {
                return AdapterAdminResult.Success("Adapter state already matches requested value.");
            }

            var result = _adminService.SetAdapterEnabled(_adapter, shouldEnable);
            if (result.IsSuccess)
            {
                _enabled = shouldEnable;
            }
            else
            {
                Diagnostics.Warning("adapter_enable_toggle_failed", result.Message, ("adapter", Name), ("shouldEnable", shouldEnable));
            }

            return result;
        }

        private string GetDebuggerDisplay() => Name;

        #region Dispose

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposedValue)
            {
                if (disposing)
                {
                    _adapter?.Dispose();
                }

                _disposedValue = true;
            }
        }

        #endregion Dispose
    }
}
