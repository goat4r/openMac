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
        public string Changed => _adapter.Changed ? "Yes" : "No";

        [OLVColumn("MAC Address", DisplayIndex = 2)]
        public string MacAddress => ActiveMac;

        [OLVColumn("Link Status", DisplayIndex = 3)]
        public string LinkStatus { get; }

        [OLVColumn("Speed", DisplayIndex = 4)]
        public string Speed => TrafficDisplay.FormatBitRate(_adapter.Speed);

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

        internal string DisplayMac => ActiveMac.Length == 0 ? string.Empty : $"{ActiveMac} ({(_adapter.Changed ? "Changed" : "Original")})";
        internal bool CanConfigure => _adapter.CanConfigure;
        internal bool DisplayChecked => _adapter.InventoryInterface?.DeviceStarted ?? Enabled;

        internal NetworkAdapter Adapter => _adapter;

        private readonly NetworkAdapter _adapter;
        private readonly AdapterAdminService _adminService;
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
            LinkStatus = adapter.LinkStatus;
            OriginalMac = adapter.OriginalMacAddress.ToString(Core.MacAddress.MacDelimiter.Dash);
            var displayVendor = adapter.HasPhysicalAddress ? adapter.OriginalVendorRecord : adapter.LookupVendor(adapter.OriginalMacAddress);
            OriginalVendorDetails = displayVendor?.Details;
            var activeVendor = adapter.HasPhysicalAddress ? adapter.ActiveVendorRecord : displayVendor;
            ActiveVendor = activeVendor?.VendorName;
            ActiveVendorDetails = activeVendor?.Details;
            ActiveMac = adapter.Changed ? adapter.ActiveMacAddress!.ToString(Core.MacAddress.MacDelimiter.Dash) : OriginalMac;
            Ipv4Addresses = adapter.GetIpv4Addresses();
            Ipv6Addresses = adapter.GetIpv6Addresses();
            Ipv4Gateways = adapter.GetIpv4Gateways();
            Ipv6Gateways = adapter.GetIpv6Gateways();
            Ipv4DnsServers = adapter.GetIpv4DnsServers();
            Ipv6DnsServers = adapter.GetIpv6DnsServers();
        }

        internal MacAddress GetRandom(string oui) => Core.MacAddress.GetNewMac(oui);

        internal AdapterAdminResult TrySetEnabled(bool shouldEnable)
        {
            if (!CanConfigure)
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
