using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;


namespace Dzmac.Core
{
    internal sealed class AdapterIpv4Address
    {
        public string Address { get; }
        public string SubnetMask { get; }

        public AdapterIpv4Address(string address, string subnetMask)
        {
            Address = address;
            SubnetMask = subnetMask;
        }
    }

    internal sealed class AdapterIpv6Address
    {
        public string Address { get; }
        public int PrefixLength { get; }

        public AdapterIpv6Address(string address, int prefixLength)
        {
            Address = address;
            PrefixLength = prefixLength;
        }
    }

    /// <summary>
    ///     Represents a Windows network interface. Wrapper around the .NET API for network
    ///     interfaces, as well as for the unmanaged device.
    /// </summary>
    /// <remarks>
    ///     The <see cref="NetworkAdapter" /> implementation is adapted from <see
    ///     href="https://github.com/sietseringers/MACAddressTool" />.
    /// </remarks>
    internal class NetworkAdapter : IDisposable
    {
        private const string UnknownVendorIdentifier = "Unknown Vendor";
        private const string RegistryClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}";
        private const string RegistryMacOverrideValueName = "NetworkAddress";
        private const string TmacOriginalMacValueName = "OriginalNetworkAddress";
        internal static readonly MacAddress UnknownMacAddress =new MacAddress("000000000000");
        private static readonly HashSet<int> StandardSuccessCodes = new HashSet<int> { 0, 1 };

        private static readonly Regex _adapterNumberPattern = new Regex("\\\"(\\d+)\\\"$");

        private readonly VendorList? _manager;
        private readonly NetworkInterface _networkInterface;
        private readonly AdapterWmiClient _wmiClient;
        private readonly AdapterRegistryClient _registryClient;
        private readonly object _syncRoot = new object();

        private ManagementObject? _adapter;
        private ManagementObject? _adapterConfig;
        private bool _wmiResolved;
        private string? _hardwareId;
        private bool? _enabled;
        private string? _registryKey;
        private bool _registryResolved;

        private bool disposedValue;

        /// <summary>
        ///     Gets the NetworkAddress registry value of this adapter.
        /// </summary>
        public MacAddress? ActiveMacAddress { get; }

        /// <summary>
        ///     Gets the vendor of the network adapter from registry.
        /// </summary>
        internal Vendor? ActiveVendorRecord => ActiveMacAddress is { } address
            ? LookupVendor(address, allowWildcard: true)
            : OriginalVendorRecord;

        /// <summary>
        ///     Checks if there is a registry MAC address defined to override vendor-provided address
        /// </summary>
        public bool Changed => ActiveMacAddress is not null;

        /// <summary>
        ///     Gets the identifier of the network adapter.
        /// </summary>
        public string ConfigId => _networkInterface.Id;

        /// <summary>
        ///     Gets the device description
        /// </summary>
        public string DeviceDescription => _networkInterface.Description;

        /// <summary>
        ///     Gets the adapter manufacturer from WMI.
        /// </summary>
        public string DeviceManufacturer
        {
            get
            {
                if (_networkInterface is KernelDebugNetworkInterface missing)
                    return missing.Manufacturer;
                EnsureWmiObjects();
                if (_adapter is null)
                {
                    return string.Empty;
                }

                try
                {
                    return _adapter.GetPropertyValue("Manufacturer") as string ?? string.Empty;
                }
                catch (Exception ex)
                {
                    Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"{ex.GetType().Name}: {ex.Message}"));
                    return string.Empty;
                }
            }
        }

        /// <summary>
        ///     Gets if the adapter is enabled or not.
        /// </summary>
        public bool Enabled
        {
            get
            {
                EnsureWmiObjects();
                return _enabled ?? false;
            }
        }

        /// <summary>
        ///     Gets the Win32 Plug and Play device ID of the logical device.
        /// </summary>
        public string HardwareId
        {
            get
            {
                EnsureWmiObjects();
                return _hardwareId ?? string.Empty;
            }
        }

        /// <summary>
        ///     Gets if the network adapter has DHCP for IPv4 enabled
        /// </summary>
        public bool IsDhcpEnabled
        {
            get
            {
                if (IsInventoryOnly)
                    return false;
                try
                {
                    return _networkInterface.GetIPProperties().GetIPv4Properties().IsDhcpEnabled;
                }
                catch (Exception ex)
                {
                    Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read DHCPv4 status. {ex.GetType().Name}: {ex.Message}"));
                    return false;
                }
            }
        }

        public bool IsIPv4Enabled { get; }
        public bool IsIPv6Enabled { get; }
        public bool IsPhysicalAdapter { get; }
        internal NetworkInterface TrafficInterface => _networkInterface;
        internal KernelDebugNetworkInterface? InventoryInterface => _networkInterface as KernelDebugNetworkInterface;
        private bool IsInventoryOnly => InventoryInterface is not null;
        // IF_TYPE_PROP_VIRTUAL (53) is used by IP-only Windows tunnel drivers.
        internal static bool IsIpOnly(NetworkInterfaceType type, int addressLength, OperationalStatus status)
            // Windows IPv6-in-IPv4 tunnels can report an eight-byte identifier instead of a MAC.
            => addressLength != 6 && status != OperationalStatus.NotPresent &&
                (type == NetworkInterfaceType.Tunnel || type == NetworkInterfaceType.Ppp || (int)type == 53);

        internal static bool IsIpOnly(NetworkInterface nic)
            => nic is not KernelDebugNetworkInterface && IsIpOnly(nic.NetworkInterfaceType, nic.GetPhysicalAddress().GetAddressBytes().Length, nic.OperationalStatus);

        internal bool InspectionOnly => IsIpOnly(_networkInterface);
        internal bool IsDisabledDevice => InventoryInterface?.IsDisabledDevice == true;
        internal bool CanConfigure => !InspectionOnly && _networkInterface.OperationalStatus != OperationalStatus.NotPresent;
        internal bool HasPhysicalAddress => _networkInterface.GetPhysicalAddress().GetAddressBytes().Length == 6;

        /// <summary>
        ///     Gets the current operational state of the network connection.
        /// </summary>
        internal uint? AdministrativeStatus { get; set; }
        public string LinkStatus
        {
            get
            {
                try
                {
                    return TrafficCounters.ReadLinkStatus(_networkInterface);
                }
                catch (NetworkInformationException)
                {
                    // A disabled or disappearing adapter can be absent from the legacy IP helper table.
                }
                var status = _networkInterface.OperationalStatus;
                var up = AdministrativeStatus == 1 || (AdministrativeStatus is null && status == OperationalStatus.Up);
                return $"{(up ? "Up" : "Down")}, {(status == OperationalStatus.Up ? "Operational" : "Non Operational")}";
            }
        }

        /// <summary>
        ///     Gets the name of the network adapter.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     Gets the MAC address as reported by the adapter.
        /// </summary>
        public MacAddress OriginalMacAddress { get; }

        /// <summary>
        ///     Gets the vendor of the network adapter.
        /// </summary>
        internal Vendor? OriginalVendorRecord { get; }

        /// <summary>
        ///     Gets the speed of the network interface.
        /// </summary>
        public long Speed => _networkInterface.Speed;

        public NetworkAdapter(NetworkInterface networkInterface, VendorList? vendorManager = null, bool isPhysicalAdapter = false, AdapterWmiClient? wmiClient = null, AdapterRegistryClient? registryClient = null)
        {
            _networkInterface = networkInterface;
            _manager = vendorManager;
            _wmiClient = wmiClient ?? new AdapterWmiClient();
            _registryClient = registryClient ?? new AdapterRegistryClient();
            IsPhysicalAdapter = isPhysicalAdapter;
            Name = _networkInterface.Name;

            if (networkInterface is KernelDebugNetworkInterface missing)
            {
                _wmiResolved = true;
                _registryResolved = true;
                _hardwareId = missing.Instance;
                _enabled = missing.AdministrativeStatus == 1;
                IsIPv4Enabled = ReadProtocolBinding("Tcpip") ?? false;
                IsIPv6Enabled = ReadProtocolBinding("Tcpip6") ?? false;
                OriginalMacAddress = TryGetPhysicalMacAddressOrUnknown();
                OriginalVendorRecord = HasPhysicalAddress ? LookupVendor(OriginalMacAddress) : null;
                return;
            }
            var props = _networkInterface.GetIPProperties();
            var ads = props.UnicastAddresses;
            IsIPv4Enabled = ReadProtocolBinding("Tcpip") ?? ads.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
            IsIPv6Enabled = ReadProtocolBinding("Tcpip6") ?? ads.Any(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6);
            OriginalMacAddress = GetOriginalMacAddress();
            OriginalVendorRecord = LookupVendor(OriginalMacAddress);
            ActiveMacAddress = GetActiveMac();
        }

        private bool? ReadProtocolBinding(string service)
        {
            if (!Guid.TryParse(ConfigId, out var guid))
                return null;
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}\Linkage");
                return (key?.GetValue("Bind") as string[])?.Contains($@"\Device\{guid:B}", StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is System.IO.IOException)
            {
                return null;
            }
        }

        public NetworkAdapter(ManagementObject? adapterObject, ManagementObject? adapterConfig, NetworkInterface networkInterface, VendorList? vendorManager = null, bool isPhysicalAdapter = false, AdapterWmiClient? wmiClient = null, AdapterRegistryClient? registryClient = null)
            : this(networkInterface, vendorManager, isPhysicalAdapter, wmiClient, registryClient)
        {
            _adapter = adapterObject;
            _adapterConfig = adapterConfig;
            _enabled = GetEnabled();
            _hardwareId = GetHardwareId();
            _wmiResolved = true;
        }

        ///  <inheritdoc/>
        public override string ToString() => $"{_networkInterface.Description} ({_networkInterface.Name})";

        /// <summary>
        ///     Tries to disable the DHCP of network adapter by setting existing IP address as static.
        /// </summary>
        /// <returns>
        ///     <c>true</c> if the operation succeeds.
        ///     <c>false</c> if the operation fails.
        /// </returns>
        /// <exception cref="Dzmac.CoreException"></exception>
        public bool TryDhcpDisable()
        {
            EnsureWmiObjects();
            if (_adapterConfig is null)
            {
                Diagnostics.Warning("dhcp_disable_skipped", "Adapter configuration object is unavailable.", ("adapter", Name));
                return false;
            }

            if (!TryExtractGateway(out var gateway)
                || !TryExtractIPConfig(out var ipAddress)
                || !TryExtractDnsConfig(out var dnsConfig))
            {
                Diagnostics.Warning("dhcp_disable_skipped", "Required WMI values are incomplete.", ("adapter", Name));
                return false;
            }

            var enableStaticResult = TryInvokeAdapterConfigMethodAndCheckSuccess("EnableStatic", ipAddress, out var enableStaticCode);
            var setGatewayResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetGateways", gateway, out var setGatewayCode);
            var setDnsResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetDNSServerSearchOrder", dnsConfig, out var setDnsCode);

            var success = enableStaticResult && setGatewayResult && setDnsResult;

            // Rollback
            if (!success)
            {
                // Set new values
                var newDnsConfig = _adapterConfig.GetMethodParameters("SetDNSServerSearchOrder");
                newDnsConfig["DNSServerSearchOrder"] = Array.Empty<string>();

                // Run command
                var enableDhcpResult = TryInvokeAdapterConfigMethodAndCheckSuccess("EnableDHCP", null, out var enableDhcpCode);
                var emptyDnsResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetDNSServerSearchOrder", newDnsConfig, out var emptyDnsCode);

                var rollbackSuccess = enableDhcpResult && emptyDnsResult;
                if (rollbackSuccess)
                {
                    Diagnostics.Warning("dhcp_disable_failed_rollback_success", "DHCP disable failed and automatic rollback succeeded.",
                        ("adapter", Name),
                        ("enableStaticCode", enableStaticCode),
                        ("setGatewayCode", setGatewayCode),
                        ("setDnsCode", setDnsCode),
                        ("enableDhcpCode", enableDhcpCode),
                        ("emptyDnsCode", emptyDnsCode));
                    return false;
                }
                else
                {
                    // something we cannot handle here.
                    Diagnostics.Error("dhcp_disable_failed_rollback_failed", null, "DHCP disable failed and rollback did not complete.",
                        ("adapter", Name),
                        ("enableStaticCode", enableStaticCode),
                        ("setGatewayCode", setGatewayCode),
                        ("setDnsCode", setDnsCode),
                        ("enableDhcpCode", enableDhcpCode),
                        ("emptyDnsCode", emptyDnsCode));

                    // Display an error dialog to the user
                    throw new DzmacException("Failed to disable DHCP");
                }
            }

            Diagnostics.Info("dhcp_disable_succeeded", ("adapter", Name));
            return true;
        }

        /// <summary>
        ///     Tries to enable the DHCP of network adapter.
        /// </summary>
        /// <returns>
        /// <returns>
        ///     <c>true</c> if the operation succeeds.
        ///     <c>false</c> if the operation fails.
        /// </returns>
        /// <exception cref="Dzmac.CoreException"></exception>
        public bool TryDhcpEnable()
        {
            EnsureWmiObjects();
            if (_adapterConfig is null)
            {
                Diagnostics.Warning("dhcp_enable_skipped", "Adapter configuration object is unavailable.", ("adapter", Name));
                return false;
            }

            // Get old values for rollback
            if (!TryExtractGateway(out var oldGateway)
                || !TryExtractIPConfig(out var oldIpAddress)
                || !TryExtractDnsConfig(out var oldDnsConfig1))
            {
                Diagnostics.Warning("dhcp_enable_skipped", "Required WMI values are incomplete.", ("adapter", Name));
                return false;
            }

            // Set new values
            var newDnsConfig = _adapterConfig.GetMethodParameters("SetDNSServerSearchOrder");
            newDnsConfig["DNSServerSearchOrder"] = Array.Empty<string>();

            // Run command
            var enableDhcpResult = TryInvokeAdapterConfigMethodAndCheckSuccess("EnableDHCP", null, out var enableDhcpCode);
            var emptyDnsResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetDNSServerSearchOrder", newDnsConfig, out var emptyDnsCode);

            var success = enableDhcpResult && emptyDnsResult;

            // Rollback
            if (!success)
            {
                var rollbackStaticResult = TryInvokeAdapterConfigMethodAndCheckSuccess("EnableStatic", oldIpAddress, out var rollbackStaticCode);
                var rollbackGatewayResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetGateways", oldGateway, out var rollbackGatewayCode);
                var rollbackDnsResult = TryInvokeAdapterConfigMethodAndCheckSuccess("SetDNSServerSearchOrder", oldDnsConfig1, out var rollbackDnsCode);

                var rollbackSuccess = rollbackStaticResult && rollbackGatewayResult && rollbackDnsResult;
                if (rollbackSuccess)
                {
                    Diagnostics.Warning("dhcp_enable_failed_rollback_success", "DHCP enable failed and automatic rollback succeeded.",
                        ("adapter", Name),
                        ("enableDhcpCode", enableDhcpCode),
                        ("emptyDnsCode", emptyDnsCode),
                        ("rollbackStaticCode", rollbackStaticCode),
                        ("rollbackGatewayCode", rollbackGatewayCode),
                        ("rollbackDnsCode", rollbackDnsCode));
                    return false;
                }
                else
                {
                    // something we cannot handle here.
                    Diagnostics.Error("dhcp_enable_failed_rollback_failed", null, "DHCP enable failed and rollback did not complete.",
                        ("adapter", Name),
                        ("enableDhcpCode", enableDhcpCode),
                        ("emptyDnsCode", emptyDnsCode),
                        ("rollbackStaticCode", rollbackStaticCode),
                        ("rollbackGatewayCode", rollbackGatewayCode),
                        ("rollbackDnsCode", rollbackDnsCode));

                    // Display an error dialog to the user
                    throw new DzmacException("Failed to enable DHCP");
                }
            }

            Diagnostics.Info("dhcp_enable_succeeded", ("adapter", Name));
            return true;
        }

        /// <summary>
        ///     Tries to set static IPv4 address list for the adapter.
        /// </summary>
        public bool TrySetIPv4Addresses(string[] ipAddresses, string[] subnetMasks)
        {
            EnsureWmiObjects();
            if (_adapterConfig is null || ipAddresses is null || subnetMasks is null || ipAddresses.Length == 0 || ipAddresses.Length != subnetMasks.Length)
            {
                return false;
            }

            var parameters = _adapterConfig.GetMethodParameters("EnableStatic");
            parameters["IPAddress"] = ipAddresses;
            parameters["SubnetMask"] = subnetMasks;
            return TryInvokeAdapterConfigMethodAndCheckSuccess("EnableStatic", parameters, out _);
        }

        /// <summary>
        ///     Tries to set IPv4 default gateway list for the adapter.
        /// </summary>
        public bool TrySetIPv4Gateways(string[] gateways, int[] metrics)
        {
            EnsureWmiObjects();
            if (_adapterConfig is null || gateways is null || metrics is null || gateways.Length == 0 || gateways.Length != metrics.Length)
            {
                return false;
            }

            var parameters = _adapterConfig.GetMethodParameters("SetGateways");
            parameters["DefaultIPGateway"] = gateways;
            if (metrics.Any(m => m > 0))
            {
                parameters["GatewayCostMetric"] = metrics.Select(m => m > 0 ? m : 1).ToArray();
            }
            return TryInvokeAdapterConfigMethodAndCheckSuccess("SetGateways", parameters, out _);
        }

        /// <summary>
        ///     Tries to set IPv4 DNS server list for the adapter.
        /// </summary>
        public bool TrySetIPv4DnsServers(string[] dnsServers)
        {
            EnsureWmiObjects();
            if (_adapterConfig is null)
            {
                return false;
            }

            var parameters = _adapterConfig.GetMethodParameters("SetDNSServerSearchOrder");
            parameters["DNSServerSearchOrder"] = dnsServers ?? Array.Empty<string>();
            return TryInvokeAdapterConfigMethodAndCheckSuccess("SetDNSServerSearchOrder", parameters, out _);
        }

        /// <summary>
        ///     Tries to release the IP address on specific DHCP-enabled network adapters.
        /// </summary>
        /// <param name="message">Message obtained from return code of the operation.</param>
        /// <returns>
        ///     <c>true</c> if the operation succeeds.
        ///     <c>false</c> if the operation fails.
        /// </returns>
        public bool TryDhcpRelease(out string message)
        {
            EnsureWmiObjects();
            var success = TryInvokeAdapterConfigMethodAndCheckSuccess("ReleaseDHCPLease", null, out var code);
            message = HResult.TranslateErrorCode(code);
            return success;
        }

        /// <summary>
        ///     Tries to renew the IP address on specific DHCP-enabled network adapters.
        /// </summary>
        /// <param name="message">Message obtained from return code of the operation.</param>
        /// <returns>
        ///     <c>true</c> if the operation succeeds.
        ///     <c>false</c> if the operation fails.
        /// </returns>
        public bool TryDhcpRenew(out string message)
        {
            EnsureWmiObjects();
            var success = TryInvokeAdapterConfigMethodAndCheckSuccess("RenewDHCPLease", null, out var code);
            message = HResult.TranslateErrorCode(code);
            return success;
        }

        public IReadOnlyList<AdapterIpv4Address> GetIpv4Addresses()
        {
            if (IsInventoryOnly)
                return Array.Empty<AdapterIpv4Address>();
            var addresses = new List<AdapterIpv4Address>();
            try
            {
                var props = _networkInterface.GetIPProperties();
                foreach (var address in props.UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    var subnetMask = address.IPv4Mask?.ToString() ?? string.Empty;
                    addresses.Add(new AdapterIpv4Address(address.Address.ToString(), subnetMask));
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read IPv4 addresses. {ex.GetType().Name}: {ex.Message}"));
            }

            return addresses;
        }

        public IReadOnlyList<AdapterIpv6Address> GetIpv6Addresses()
        {
            if (IsInventoryOnly)
                return Array.Empty<AdapterIpv6Address>();
            var addresses = new List<AdapterIpv6Address>();
            try
            {
                var props = _networkInterface.GetIPProperties();
                foreach (var address in props.UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetworkV6)
                    {
                        continue;
                    }

                    var normalizedAddress = NormalizeIpAddress(address.Address);
                    if (addresses.Any(a => string.Equals(a.Address, normalizedAddress, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    addresses.Add(new AdapterIpv6Address(normalizedAddress, address.PrefixLength));
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read IPv6 addresses. {ex.GetType().Name}: {ex.Message}"));
            }

            return addresses;
        }

        public IReadOnlyList<string> GetIpv4Gateways() => GetGateways(AddressFamily.InterNetwork);

        public IReadOnlyList<string> GetIpv6Gateways() => GetGateways(AddressFamily.InterNetworkV6);

        public IReadOnlyList<string> GetIpv4DnsServers() => GetDnsServers(AddressFamily.InterNetwork);

        public IReadOnlyList<string> GetIpv6DnsServers() => GetDnsServers(AddressFamily.InterNetworkV6);

        private string? _wifiProfile;

        public bool TryDisableAdapter()
        {
            // Read before the restart: the profile is only known while connected. A refused address restarts the
            // adapter again before it has reconnected, so keep the last known profile.
            _wifiProfile = WifiLink?.CurrentProfile() ?? _wifiProfile;
            return TrySetAdapterEnabled(false);
        }

        public bool TryEnableAdapter()
        {
            if (!TrySetAdapterEnabled(true)) return false;
            if (_wifiProfile is { } profile && WifiLink is { } link) WifiRejoin.Run(link, profile);
            return true;
        }

        private IWifiLink? WifiLink => !IsInventoryOnly && _networkInterface.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
            && Guid.TryParse(_networkInterface.Id, out var id) ? new WindowsWifiLink(id) : null;

        /// <summary>How long Windows may take to enable or disable an adapter before OpenMAC stops waiting.</summary>
        internal static int AdapterStateTimeoutMs { get; set; } = 30000;
        internal int? StateTimeoutOverrideMs { get; set; }
        internal bool StateTimedOut { get; private set; }

        /// <summary>
        ///     Enables or disables the adapter, giving up after <see cref="AdapterStateTimeoutMs"/>. Some drivers never
        ///     return from a state change; TMAC then froze, sometimes until a hard power-off. OpenMAC reports a failure
        ///     instead and leaves the request running in the background.
        /// </summary>
        private bool TrySetAdapterEnabled(bool enable)
        {
            if (RequestAdapterState(enable)) return true;
            // Windows stores a disable request even for an adapter that was just unplugged, so it would come back
            // disabled. An enable request clears that mark, although it reports the device as missing.
            if (IsRemoved) DeviceStateChanger.TryEnableGlobal(HardwareId, out _);
            return false;
        }

        /// <summary>Whether the hardware is no longer connected, for example a USB adapter that was pulled out.</summary>
        internal bool IsRemoved => HardwareId is { Length: > 0 } instance && RemovedAdapters.IsGone(instance);

        private bool RequestAdapterState(bool enable)
        {
            var action = enable ? "enable" : "disable";
            StateTimedOut = false;
            var timeout = StateTimeoutOverrideMs ?? AdapterStateTimeoutMs;
            var request = Task.Factory.StartNew(() => TrySetAdapterEnabledCore(enable), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                if (request.Wait(timeout))
                {
                    return request.Result;
                }
            }
            catch (AggregateException ex)
            {
                Diagnostics.Warning($"adapter_{action}_failed", ex.InnerException?.Message ?? ex.Message, ("adapter", Name));
                return false;
            }

            StateTimedOut = true;
            Diagnostics.Warning($"adapter_{action}_timeout", $"Windows did not finish the {action} request within {timeout / 1000} s.", ("adapter", Name));
            return false;
        }

        private bool TrySetAdapterEnabledCore(bool enable)
        {
            var action = enable ? "enable" : "disable";
            EnsureWmiObjects();
            if (_adapter is null)
            {
                // A disabled device has no WMI adapter object; change its state through SetupAPI instead.
                var instanceId = InventoryInterface?.Instance ?? GetHardwareId();
                var changed = enable
                    ? DeviceStateChanger.TryEnableGlobal(instanceId, out var setupError)
                    : DeviceStateChanger.TryDisableGlobal(instanceId, out setupError);
                if (changed)
                {
                    Diagnostics.Info($"adapter_{action}_succeeded", ("adapter", Name), ("method", "SetupDiChangeState"));
                    return true;
                }

                Diagnostics.Warning($"adapter_{action}_skipped", "Adapter WMI object is unavailable and SetupAPI failed.", ("adapter", Name), ("error", setupError));
                return false;
            }

            if (!enable)
            {
                // Disable like TMAC (global scope) so Enable-NetAdapter, Device Manager and TMAC -en can undo it.
                // Win32_NetworkAdapter.Enable below clears both scopes, so enabling stays on WMI.
                if (DeviceStateChanger.TryDisableGlobal(GetHardwareId(), out var setupError))
                {
                    Diagnostics.Info("adapter_disable_succeeded", ("adapter", Name), ("method", "SetupDiChangeState"));
                    return true;
                }

                Diagnostics.Warning("adapter_disable_setupapi_failed", "SetupDiChangeState failed; using WMI.", ("adapter", Name), ("error", setupError));
            }

            var method = enable ? "Enable" : "Disable";
            var result = _adapter.InvokeMethod(method, null);
            if (result is null)
            {
                Diagnostics.Warning($"adapter_{action}_failed", $"{(enable ? "Enable" : "Disable")} command returned null.", ("adapter", Name));
                return false;
            }

            var returnCode = SafeConvertToInt(result);
            var success = IsSuccessfulWmiReturnCode(method, returnCode);
            if (success)
            {
                Diagnostics.Info($"adapter_{action}_succeeded", ("adapter", Name));
            }
            else
            {
                Diagnostics.Warning($"adapter_{action}_failed", $"{(enable ? "Enable" : "Disable")} command returned non-zero.", ("adapter", Name));
            }

            return success;
        }

        public bool IsAdapterEnabled()
        {
            // WMI's NetEnabled is also false for an enabled adapter without a cable or a joined Wi-Fi network, which
            // made a finished restart look like a hardware timeout. Windows' administrative state is not affected.
            if (!InspectionOnly && ReadLiveEnabled(NetworkInterface.GetAllNetworkInterfaces, TrafficCounters.ReadAdminStatus) is bool live)
            {
                return live;
            }

            EnsureWmiObjects();
            if (_adapter is null)
            {
                return false;
            }

            try
            {
                // _adapter.Get() can hang indefinitely when AV/VPN drivers make WMI
                // unresponsive without ever throwing. Run it with a 2-second timeout so
                // the calling polling loop can still honour its CancellationToken.
                if (!Task.Run(() => _adapter.Get()).Wait(TimeSpan.FromSeconds(2)))
                {
                    Diagnostics.Warning("adapter_wmi_get_timeout", "WMI Get() timed out after 2 s.", ("adapter", Name));
                    return false;
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"{ex.GetType().Name}: {ex.Message}"));
                return false;
            }

            return GetEnabled();
        }

        /// <summary>Whether Windows has the adapter enabled, or null when it can't say. A disabled adapter is not listed.</summary>
        internal bool? ReadLiveEnabled(Func<NetworkInterface[]> list, Func<NetworkInterface, uint> adminStatus)
        {
            try
            {
                var live = list().FirstOrDefault(i => string.Equals(i.Id, _networkInterface.Id, StringComparison.OrdinalIgnoreCase));
                return live is null ? false : adminStatus(live) == 1;
            }
            catch (NetworkInformationException ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"{ex.GetType().Name}: {ex.Message}"));
                return null;
            }
        }

        public MacAddress? GetLiveLinkAddress()
        {
            try
            {
                var liveInterface = NetworkInterface.GetAllNetworkInterfaces()
                    .FirstOrDefault(i => string.Equals(i.Id, _networkInterface.Id, StringComparison.OrdinalIgnoreCase));
                if (liveInterface is null)
                {
                    return null;
                }

                var physicalAddressBytes = liveInterface.GetPhysicalAddress().GetAddressBytes();
                if (physicalAddressBytes.Length != 6)
                {
                    return null;
                }
                
                return new MacAddress(MacAddress.MacToString(physicalAddressBytes));
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"{ex.GetType().Name}: {ex.Message}"));
                return null;
            }
        }

        public void EnsureNetworkAddressRegistryParameter()
        {
            var registryKey = GetRegistryKey();
            if (string.IsNullOrWhiteSpace(registryKey))
                throw new DzmacException("Could not locate the adapter's registry key.");
            _registryClient.EnsureNetworkAddressParameter(registryKey);
        }

        /// <summary>
        ///     Sets and resets the NetworkAddress registry value of this adapter.
        /// </summary>
        /// <param name="mac">
        ///     The nullable value either an instance of <see cref="MacAddress"/>.
        ///     or null (to restore).
        /// </param>
        /// <returns>
        ///     <c>true</c> if the operation succeeds.
        ///     <c>false</c> if the operation fails.
        /// </returns>
        /// <exception cref="Dzmac.CoreException"> </exception>
        public bool TrySetRegistryMac(MacAddress? mac, bool persistOriginalRecord = true)
        {
            var shouldReenable = false;

            try
            {
                var targetMac = mac is not null ? mac.ToString() : string.Empty;
                Diagnostics.Info("registry_mac_update_started", ("adapter", Name), ("targetMac", string.IsNullOrEmpty(targetMac) ? "<restore>" : targetMac));
                return UpdateRegistryMac(GetRegistryKey(), targetMac, _networkInterface.Description, persistOriginalRecord, out shouldReenable);
            }
            catch (Exception ex)
            {
                Diagnostics.Error("registry_mac_update_failed", ex, null, ("adapter", Name));
                throw new DzmacException(ex.Message, ex);
            }
            finally
            {
                if (shouldReenable && !TryEnableAdapter())
                {
                    Diagnostics.Error("adapter_reenable_failed", null, "Failed to re-enable network adapter.", ("adapter", Name));
                }
            }
        }

        /// <summary>
        ///     Deletes this adapter's registry key from the network adapter class hive.
        /// </summary>
        /// <returns>
        ///     A tuple where <c>Success</c> indicates whether deletion succeeded and
        ///     <c>Message</c> contains a user-facing result message.
        /// </returns>
        public (bool Success, string Message) TryDeleteFromRegistry()
        {
            try
            {
                var registryKey = GetRegistryKey();
                if (string.IsNullOrWhiteSpace(registryKey))
                {
                    return (false, "Could not locate the adapter's registry key.");
                }

                if (!_registryClient.TryValidateAdapterDescription(registryKey, _networkInterface.Description))
                {
                    return (false, "Adapter validation failed for the selected registry key.");
                }

                _registryClient.DeleteKeyTree(registryKey);
                return (true, "Deleted adapter registry key.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private int ExtractDeviceNumber()
        {
            if (_adapter is null)
            {
                return -1;
            }

            // Extract adapter number; this should correspond to the keys under HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}
            Match? match;
            try
            {
                match = _adapterNumberPattern.Match(_adapter.Path.RelativePath);
            }
            catch (RegexMatchTimeoutException)
            {
                return -1;
            }

            if (match is null || !int.TryParse(match.Groups[1].Value, out var deviceNumber))
            {
                return -1;
            }

            return deviceNumber;
        }

        private bool TryExtractDnsConfig(out ManagementBaseObject? dnsParams)
        {
            dnsParams = null;
            if (_adapterConfig is null)
            {
                Debug.WriteLine($"[{nameof(NetworkAdapter)}] DNS extraction failed for adapter '{Name}': adapter config object is null.");
                return false;
            }

            var dnsServerSearchOrder = _adapterConfig.GetPropertyValue("DNSServerSearchOrder") as string[] ?? Array.Empty<string>();
            dnsParams = _adapterConfig.GetMethodParameters("SetDNSServerSearchOrder");
            dnsParams["DNSServerSearchOrder"] = dnsServerSearchOrder;
            return true;
        }

        private bool TryExtractGateway(out ManagementBaseObject? gatewayParams)
        {
            gatewayParams = null;
            if (_adapterConfig is null)
            {
                Debug.WriteLine($"[{nameof(NetworkAdapter)}] Gateway extraction failed for adapter '{Name}': adapter config object is null.");
                return false;
            }

            var gatewayAddress = _adapterConfig.GetPropertyValue("DefaultIPGateway") as string[] ?? Array.Empty<string>();
            gatewayParams = _adapterConfig.GetMethodParameters("SetGateways");
            gatewayParams["DefaultIPGateway"] = gatewayAddress;
            return true;
        }

        private bool TryExtractIPConfig(out ManagementBaseObject? ipParams)
        {
            ipParams = null;
            if (_adapterConfig is null)
            {
                Debug.WriteLine($"[{nameof(NetworkAdapter)}] IP extraction failed for adapter '{Name}': adapter config object is null.");
                return false;
            }
            if (_adapterConfig.GetPropertyValue("IPAddress") is not string[] ipAddresses || _adapterConfig.GetPropertyValue("IPSubnet") is not string[] subnetMasks || ipAddresses.Length == 0 || subnetMasks.Length == 0)
            {
                Debug.WriteLine($"[{nameof(NetworkAdapter)}] IP extraction failed for adapter '{Name}': missing IPAddress/IPSubnet values.");
                return false;
            }

            var ipAddress = ipAddresses[0];
            var subnetMask = subnetMasks[0];

            ipParams = _adapterConfig.GetMethodParameters("EnableStatic");
            ipParams["IPAddress"] = new string[] { ipAddress };
            ipParams["SubnetMask"] = new string[] { subnetMask };
            return true;
        }

        private MacAddress? GetActiveMac()
        {
            object? address;
            try
            {
                var registryKey = GetRegistryKey();
                if (string.IsNullOrWhiteSpace(registryKey))
                {
                    return null;
                }

                address = _registryClient.ReadValue(registryKey, RegistryMacOverrideValueName);
                // An empty NetworkAddress is no override: Windows and TMAC both use the hardware address.
                if (address is null || string.IsNullOrWhiteSpace(address.ToString()))
                {
                    return null;
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read active MAC from registry. {ex.GetType().Name}: {ex.Message}"));
                return null;
            }
            return ParseStoredAddress(address);
        }

        internal static MacAddress? ParseStoredAddress(object? value)
        {
            if (value is not string text || text.Length > 32) return null;
            var hex = text.Trim().Replace("-", "").Replace(":", "").ToUpperInvariant();
            return hex.Length == 12 && MacAddress.IsValidMac(hex) ? new MacAddress(hex) : null;
        }

        internal Vendor? LookupVendor(MacAddress address, bool allowWildcard = false)
        {
            if (_manager is null)
            {
                return null;
            }

            return _manager.FindAdapterDisplayVendor(address, allowWildcard) ?? new Vendor(string.Empty, UnknownVendorIdentifier);
        }

        private bool GetEnabled()
        {
            // IP-only tunnels can be operational without a Win32_NetworkAdapter row.
            if (InspectionOnly)
            {
                try { return TrafficCounters.ReadAdminStatus(_networkInterface) == 1; }
                catch (NetworkInformationException)
                {
                    return _networkInterface.OperationalStatus == OperationalStatus.Up;
                }
            }
            var enabled = _adapter?["NetEnabled"];
            if (enabled is bool netEnabled)
            {
                return netEnabled;
            }

            // CIM_NetworkAdapter fallback: 2 = Enabled
            var enabledState = _adapter?["EnabledState"];
            if (enabledState is not null && ushort.TryParse(enabledState.ToString(), out var state))
            {
                return state == 2;
            }

            return false;
        }

        private string GetHardwareId()
        {
            var hardwareId = _adapter?["PNPDeviceID"];
            if (hardwareId is string pnpDeviceId)
            {
                return pnpDeviceId;
            }

            // CIM_NetworkAdapter fallback
            var deviceId = _adapter?["DeviceID"];
            if (deviceId is string cimDeviceId)
            {
                return cimDeviceId;
            }

            return string.Empty;
        }

        private MacAddress GetOriginalMacAddress()
        {
            // The factory address the driver reports is authoritative. TMAC's OriginalNetworkAddress record holds the
            // first address TMAC saw, which is wrong when the adapter was already changed at that time
            // (https://blog.technitium.com/2014/06/fixing-wrong-original-mac-address-in.html), so it is only a fallback.
            if (PermanentAddressReader.TryRead(_networkInterface.Id) is { } permanent)
            {
                return permanent;
            }

            try
            {
                var registryKey = GetRegistryKey();
                if (!string.IsNullOrWhiteSpace(registryKey)
                    && _registryClient.ReadValue(registryKey!, TmacOriginalMacValueName) is { } address)
                {
                    if (ParseStoredAddress(address) is { } saved) return saved;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                Diagnostics.Warning("original_mac_record_unreadable", ex.Message, ("adapter", Name));
            }

            return TryGetPhysicalMacAddressOrUnknown();
        }
        /// <summary>The address the adapter currently uses, or null when it reports none.</summary>
        internal MacAddress? ReadObservedMacAddress()
        {
            var bytes = _networkInterface.GetPhysicalAddress().GetAddressBytes();
            return bytes.Length == 6 ? new MacAddress(MacAddress.MacToString(bytes)) : null;
        }

        private MacAddress TryGetPhysicalMacAddressOrUnknown()
        {
            var physicalAddressBytes = _networkInterface.GetPhysicalAddress().GetAddressBytes();
            if (physicalAddressBytes.Length != 6)
            {
                return UnknownMacAddress;
            }

            return new MacAddress(MacAddress.MacToString(physicalAddressBytes));
        }

        /// <summary>
        ///     Gets the registry key associated to this adapter.
        /// </summary>
        /// <summary>The adapter's driver key under HKLM (Control\Class\{4D36E972...}\nnnn), or an empty string.</summary>
        internal string DriverRegistryKey => GetRegistryKey();

        private string GetRegistryKey()
        {
            lock (_syncRoot)
            {
                if (_registryResolved)
                {
                    return _registryKey ?? string.Empty;
                }

                _registryResolved = true;
                _registryKey = TryResolveRegistryKey();

                if (string.IsNullOrWhiteSpace(_registryKey) && !_wmiResolved)
                {
                    EnsureWmiObjects();
                    var deviceNumber = ExtractDeviceNumber();
                    if (deviceNumber >= 0)
                    {
                        _registryKey = $@"{RegistryClassKey}\{deviceNumber:D4}";
                    }
                }

                return _registryKey ?? string.Empty;
            }
        }

        private string? TryResolveRegistryKey()
        {
            var registryKey = _registryClient.TryResolveRegistryKey(RegistryClassKey, ConfigId);
            if (!string.IsNullOrWhiteSpace(registryKey))
            {
                return registryKey;
            }

            Debug.WriteLine($"[{nameof(NetworkAdapter)}] Failed to resolve registry key from class map for adapter '{Name}'.");
            return null;
        }

        private void EnsureWmiObjects()
        {
            lock (_syncRoot)
            {
                if (_wmiResolved)
                {
                    return;
                }

                _wmiResolved = true;
                if (!_wmiClient.TryResolveByConfigId(ConfigId, out var adapterObject, out var adapterConfigObject))
                {
                    Debug.WriteLine($"[{nameof(NetworkAdapter)}] Failed to resolve WMI objects for adapter '{Name}'.");
                    _adapter = null;
                    _adapterConfig = null;
                }
                else
                {
                    _adapter = adapterObject;
                    _adapterConfig = adapterConfigObject;
                }

                _enabled = GetEnabled();
                _hardwareId = GetHardwareId();
            }
        }

        internal static ManagementObject? CreateBoundManagementObject(ManagementObject? sourceObject)
        {
            if (sourceObject is null)
            {
                return null;
            }

            try
            {
                var boundObject = new ManagementObject(sourceObject.Path.Path);
                boundObject.Get();
                return boundObject;
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("detail", $"{ex.GetType().Name}: {ex.Message}"));
                return null;
            }
        }

        private int SafeConvertToInt(object obj)
        {
            try
            {
                return Convert.ToInt32(obj);
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to convert WMI return code to int. {ex.GetType().Name}: {ex.Message}"));
                return -1;
            }
        }

        private bool TryInvokeAdapterConfigMethod(string methodName, ManagementBaseObject? inParameters, out int returnCode)
        {
            returnCode = -1;
            if (_adapterConfig is null)
            {
                Diagnostics.Warning("adapter_config_method_skipped", "Adapter configuration object is unavailable.", ("adapter", Name), ("method", methodName));
                return false;
            }

            try
            {
                var result = _adapterConfig.InvokeMethod(methodName, inParameters, null);
                if (result is null)
                {
                    Diagnostics.Warning("adapter_config_method_failed", "WMI method returned null result.", ("adapter", Name), ("method", methodName));
                    return false;
                }

                returnCode = SafeConvertToInt(result.GetPropertyValue("ReturnValue"));
                return true;
            }
            catch (InvalidOperationException ex)
            {
                Diagnostics.Warning("adapter_config_method_invalid_operation", ex.Message, ("adapter", Name), ("method", methodName));
                return false;
            }
            catch (ManagementException ex)
            {
                Diagnostics.Warning("adapter_config_method_management_exception", ex.Message, ("adapter", Name), ("method", methodName));
                return false;
            }
        }

        private bool TryInvokeAdapterConfigMethodAndCheckSuccess(string methodName, ManagementBaseObject? inParameters, out int returnCode)
        {
            if (!TryInvokeAdapterConfigMethod(methodName, inParameters, out returnCode))
            {
                return false;
            }

            if (IsSuccessfulWmiReturnCode(methodName, returnCode))
            {
                return true;
            }

            Diagnostics.Warning(
                "adapter_config_method_non_success_code",
                "WMI method returned non-success code.",
                ("adapter", Name),
                ("method", methodName),
                ("returnCode", returnCode));
            return false;
        }

        private static bool IsSuccessfulWmiReturnCode(string methodName, int returnCode)
        {
            if (StandardSuccessCodes.Contains(returnCode))
            {
                return true;
            }

            // Some providers can report "already in requested state" during Enable/Disable.
            if ((string.Equals(methodName, "Enable", StringComparison.OrdinalIgnoreCase)
                || string.Equals(methodName, "Disable", StringComparison.OrdinalIgnoreCase))
                && returnCode == 5)
            {
                return true;
            }

            return false;
        }

        private IReadOnlyList<string> GetGateways(AddressFamily family)
        {
            if (IsInventoryOnly)
                return Array.Empty<string>();
            var gateways = new List<string>();
            try
            {
                var props = _networkInterface.GetIPProperties();
                foreach (var gatewayAddress in props.GatewayAddresses)
                {
                    if (gatewayAddress.Address.AddressFamily == family)
                    {
                        var normalizedAddress = NormalizeIpAddress(gatewayAddress.Address);
                        if (!gateways.Any(g => string.Equals(g, normalizedAddress, StringComparison.OrdinalIgnoreCase)))
                        {
                            gateways.Add(normalizedAddress);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read gateway addresses. {ex.GetType().Name}: {ex.Message}"));
            }

            return gateways;
        }

        private IReadOnlyList<string> GetDnsServers(AddressFamily family)
        {
            if (IsInventoryOnly)
                return Array.Empty<string>();
            var dnsServers = new List<string>();
            try
            {
                var props = _networkInterface.GetIPProperties();
                foreach (var dnsAddress in props.DnsAddresses)
                {
                    if (dnsAddress.AddressFamily == family)
                    {
                        var normalizedAddress = NormalizeIpAddress(dnsAddress);
                        if (!dnsServers.Any(d => string.Equals(d, normalizedAddress, StringComparison.OrdinalIgnoreCase)))
                        {
                            dnsServers.Add(normalizedAddress);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Debug("adapter_read_failed", ("adapter", Name), ("detail", $"Failed to read DNS server addresses. {ex.GetType().Name}: {ex.Message}"));
            }

            return dnsServers;
        }

        private static string NormalizeIpAddress(IPAddress address)
        {
            var formatted = address.ToString();

            // Link-local IPv6 addresses may include a scope ID suffix (e.g. "%12").
            // TMAC-style display should show the raw address without interface scope marker.
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var scopeSeparator = formatted.IndexOf('%');
                if (scopeSeparator >= 0)
                {
                    return formatted.Substring(0, scopeSeparator);
                }
            }

            return formatted;
        }

        /// <summary>
        ///     Registry helper function
        /// </summary>
        /// <param name="registryKey">Registry key path to access</param>
        /// <param name="newMac">New mac address without delimiters or empty string to reset.</param>
        /// <param name="description">Network adapter description to find the adapter.</param>
        /// <param name="shouldReenable">A bool value to trigger Disable/Enable commands</param>
        /// <exception cref="Dzmac.CoreException"></exception>
        /// <exception cref="System.Security.SecurityException"></exception>
        /// <exception cref="System.IO.IOException"></exception>
        /// <exception cref="UnauthorizedAccessException"></exception>
        private bool UpdateRegistryMac(string registryKey, string newMac, string description, bool persistOriginalRecord, out bool shouldReenable)
        {
            // If the value is not the empty string, we want to set NetworkAddress to it, so it had
            // better be valid
            if (newMac.Length > 0 && !MacAddress.IsValidMac(newMac))
            {
                throw new DzmacException(newMac + " is not a valid mac address");
            }

            // Sanity check
            if (!_registryClient.TryValidateAdapterDescription(registryKey, description))
            {
                throw new DzmacException("Adapter not found in registry");
            }

            // Attempt to disable the adapter
            if (!TryDisableAdapter())
            {
                throw new DzmacException("Failed to disable network adapter.");
            }

            // If we're here the adapter has been disabled, so we set the flag that will
            // re-enable it in the finally block
            shouldReenable = true;

            ApplyRegistryMacValues(registryKey, newMac, persistOriginalRecord);
            return true;
        }

        public bool TryUpdateRegistryMacValue(MacAddress? mac, bool persistOriginalRecord = true)
        {
            var targetMac = mac is not null ? mac.ToString() : string.Empty;
            var registryKey = GetRegistryKey();

            if (!_registryClient.TryValidateAdapterDescription(registryKey, _networkInterface.Description))
            {
                throw new DzmacException("Adapter not found in registry");
            }

            if (targetMac.Length > 0 && !MacAddress.IsValidMac(targetMac))
            {
                throw new DzmacException(targetMac + " is not a valid mac address");
            }

            ApplyRegistryMacValues(registryKey, targetMac, persistOriginalRecord);
            return true;
        }

        public bool ClearRegistryMacOverride(bool rememberOriginalIfUnchanged = false)
        {
            var registryKey = GetRegistryKey();
            if (string.IsNullOrWhiteSpace(registryKey)
                || !_registryClient.TryValidateAdapterDescription(registryKey, _networkInterface.Description))
            {
                return false;
            }

            if (rememberOriginalIfUnchanged
                && _registryClient.ReadValue(registryKey, RegistryMacOverrideValueName) is null
                && _registryClient.ReadValue(registryKey, TmacOriginalMacValueName) is null
                && (PermanentAddressReader.TryRead(_networkInterface.Id) ?? GetLiveLinkAddress()) is { } original && !original.Equals(UnknownMacAddress))
            {
                _registryClient.SetStringValue(registryKey, TmacOriginalMacValueName, original.ToString(MacAddress.MacDelimiter.Dash));
            }

            _registryClient.DeleteValue(registryKey, RegistryMacOverrideValueName);
            return true;
        }

        /// <summary>
        ///     Records the connection's current address as the dashed original-address record when none exists.
        ///     TMAC does this for each listed connection whenever a command names a connection, even if the command
        ///     then fails. An existing record is kept, even when it differs from the live address.
        /// </summary>
        public bool RecordOriginalAddressIfAbsent() => RecordOriginalAddressIfAbsent(PermanentAddressReader.TryRead(_networkInterface.Id) ?? GetLiveLinkAddress());

        internal bool RecordOriginalAddressIfAbsent(MacAddress? liveAddress)
        {
            var registryKey = GetRegistryKey();
            if (string.IsNullOrWhiteSpace(registryKey) || liveAddress is null || liveAddress.Equals(UnknownMacAddress)
                || !_registryClient.TryValidateAdapterDescription(registryKey, _networkInterface.Description)
                || !string.IsNullOrEmpty(_registryClient.ReadValue(registryKey, TmacOriginalMacValueName)?.ToString()))
            {
                // TMAC also replaces an empty record.
                return false;
            }

            _registryClient.SetStringValue(registryKey, TmacOriginalMacValueName, liveAddress.ToString(MacAddress.MacDelimiter.Dash));
            return true;
        }

        /// <summary>
        ///     Stores or removes the persistent override without restarting the connection. Like TMAC's persistent
        ///     command-line options, Windows applies it when the connection next restarts (for example with -re).
        ///     The original-address record is kept.
        /// </summary>
        public void StoreRegistryMacOverride(MacAddress? mac)
        {
            var registryKey = GetRegistryKey();
            if (string.IsNullOrWhiteSpace(registryKey) || !_registryClient.TryValidateAdapterDescription(registryKey, _networkInterface.Description))
            {
                throw new DzmacException("Adapter not found in registry");
            }

            if (mac is null)
            {
                _registryClient.DeleteValue(registryKey, RegistryMacOverrideValueName);
                return;
            }

            var targetMac = mac.ToString();
            if (!MacAddress.IsValidMac(targetMac))
            {
                throw new DzmacException(targetMac + " is not a valid mac address");
            }

            _registryClient.EnsureNetworkAddressParameter(registryKey);
            _ = RecordOriginalAddressIfAbsent();
            _registryClient.SetStringValue(registryKey, RegistryMacOverrideValueName, targetMac);
        }

        /// <summary>
        ///     -ro: removes the override and the record, restarts the connection, then records the restored address,
        ///     matching TMAC.
        /// </summary>
        public bool TryRestoreOriginalRecord()
        {
            if (!TrySetRegistryMac(null))
            {
                return false;
            }

            var wait = Stopwatch.StartNew();
            MacAddress? live;
            while ((live = GetLiveLinkAddress()) is null && wait.ElapsedMilliseconds < 15000)
            {
                System.Threading.Thread.Sleep(250);
            }

            _ = RecordOriginalAddressIfAbsent(live);
            return true;
        }

        private void ApplyRegistryMacValues(string registryKey, string targetMac, bool persistOriginalRecord)
        {
            if (targetMac.Length == 0)
            {
                _registryClient.DeleteValue(registryKey, RegistryMacOverrideValueName);
                _registryClient.DeleteValue(registryKey, TmacOriginalMacValueName);
                return;
            }

            // TMAC stores this record in dashed form and keeps it for non-persistent changes,
            // recording the live hardware address when no override or record exists yet.
            if (persistOriginalRecord)
            {
                _registryClient.SetStringValue(registryKey, TmacOriginalMacValueName, OriginalMacAddress.ToString(MacAddress.MacDelimiter.Dash));
            }
            else if (_registryClient.ReadValue(registryKey, RegistryMacOverrideValueName) is null
                && _registryClient.ReadValue(registryKey, TmacOriginalMacValueName) is null
                && (PermanentAddressReader.TryRead(_networkInterface.Id) ?? GetLiveLinkAddress()) is { } original && !original.Equals(UnknownMacAddress))
            {
                _registryClient.SetStringValue(registryKey, TmacOriginalMacValueName, original.ToString(MacAddress.MacDelimiter.Dash));
            }

            _registryClient.SetStringValue(registryKey, RegistryMacOverrideValueName, targetMac);
        }

        #region Dispose

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _adapter?.Dispose();
                    _adapterConfig?.Dispose();
                }

                _adapter = null;
                _adapterConfig = null;

                disposedValue = true;
            }
        }

        #endregion Dispose
    }
}
