using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace Dzmac.Core
{
    /// <summary>How likely a MAC change is to take effect on an adapter.</summary>
    internal enum MacChangeSupport
    {
        Unknown,
        Supported,
        Likely,
        Unlikely,
        Unsupported,
    }

    /// <summary>What kind of connection an adapter is.</summary>
    internal enum AdapterKind
    {
        Ethernet,
        WiFi,
        Cellular,
        Bluetooth,
        Virtual,
        Bridge,
        WiFiDirect,
        Debug,
        Other,
    }

    /// <summary>The result of <see cref="AdapterCapabilities.Probe"/>.</summary>
    internal sealed class AdapterCapability
    {
        public MacChangeSupport Support { get; set; } = MacChangeSupport.Unknown;
        public AdapterKind Kind { get; set; } = AdapterKind.Other;
        public bool DriverOffersNetworkAddress { get; set; }
        public bool WindowsRandomAddresses { get; set; }
        public bool LocallyAdministeredOnly { get; set; }
        public List<string> Reasons { get; } = new List<string>();

        public string Summary => Support switch
        {
            MacChangeSupport.Supported => "supported" + (LocallyAdministeredOnly ? " (use a locally administered address, for example 02-...)" : string.Empty),
            MacChangeSupport.Likely => "probably works" + (LocallyAdministeredOnly ? " with a locally administered address (02-...)" : string.Empty),
            MacChangeSupport.Unlikely => "probably ignored by the driver: " + (Reasons.FirstOrDefault() ?? string.Empty),
            MacChangeSupport.Unsupported => "not possible: " + (Reasons.FirstOrDefault() ?? string.Empty),
            _ => "unknown",
        };

        public IDictionary<string, object?> ToDictionary() => new Dictionary<string, object?>
        {
            ["support"] = Support.ToString().ToLowerInvariant(),
            ["kind"] = Kind.ToString().ToLowerInvariant(),
            ["driverOffersNetworkAddress"] = DriverOffersNetworkAddress,
            ["windowsRandomAddresses"] = WindowsRandomAddresses,
            ["locallyAdministeredOnly"] = LocallyAdministeredOnly,
            ["summary"] = Summary,
            ["reasons"] = Reasons.ToList(),
        };
    }

    /// <summary>
    ///     Predicts, before a change, whether an adapter will take a new MAC address, and explains why not. Windows does
    ///     not validate the NetworkAddress value (each driver decides), so this is advice; the live address after a
    ///     change is what counts.
    /// </summary>
    internal static class AdapterCapabilities
    {
        // IF_TYPE_* values from ipifcons.h.
        private const int IfTypeEthernet = 6;
        private const int IfTypeWifi = 71;
        private const int IfTypeTunnel = 131;
        private const int IfTypeWwanPp = 243;
        private const int IfTypeWwanPp2 = 244;

        // NDIS_PHYSICAL_MEDIUM values.
        private const int PhysicalMediumWirelessLan = 1;
        private const int PhysicalMediumWirelessWan = 8;
        private const int PhysicalMediumNative80211 = 9;
        private const int PhysicalMediumBluetooth = 10;

        public static AdapterCapability? Probe(NetworkAdapter adapter)
        {
            try
            {
                if (adapter.IsDisabledDevice)
                    return new AdapterCapability { Reasons = { "Enable the device to check driver support." } };
                if (adapter.InspectionOnly)
                    return new AdapterCapability
                    {
                        Kind = AdapterKind.Virtual, Support = MacChangeSupport.Unsupported,
                        Reasons = { "IP-only interface without a hardware address" }
                    };
                var key = adapter.DriverRegistryKey;
                using var driver = string.IsNullOrWhiteSpace(key) ? null : Registry.LocalMachine.OpenSubKey(key);
                return Evaluate(new ProbeInput
                {
                    Name = adapter.Name,
                    Description = adapter.DeviceDescription,
                    HardwareId = adapter.HardwareId,
                    ComponentId = driver?.GetValue("ComponentId") as string,
                    Provider = driver?.GetValue("ProviderName") as string,
                    IfType = ReadInt(driver, "*IfType"),
                    PhysicalMedium = ReadInt(driver, "*PhysicalMediaType"),
                    HasNetworkAddressParameter = HasNetworkAddressParameter(driver),
                    WindowsRandomAddresses = ReadWindowsRandomAddresses(adapter.ConfigId),
                    EarlierRefusal = ChangeHistory.Read(500).Any(r => string.Equals(r.ConfigId, adapter.ConfigId, StringComparison.OrdinalIgnoreCase)
                        && !r.Success && (r.Code == "hw_locked" || r.Code == "not_applied")),
                    EarlierSuccess = ChangeHistory.Read(500).Any(r => string.Equals(r.ConfigId, adapter.ConfigId, StringComparison.OrdinalIgnoreCase)
                        && r.Success && r.Code == "ok" && r.Action != "restore"),
                });
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                Diagnostics.Debug("adapter_capability_probe_failed", ("adapter", adapter.Name), ("detail", ex.Message));
                return null;
            }
        }

        /// <summary>
        ///     Whether this adapter has already ignored a locally administered address (02-...) and never accepted any, so
        ///     advice to try one would not help.
        /// </summary>
        internal static bool IgnoredLocalAddress(string configId)
        {
            var records = ChangeHistory.Read(500).Where(r => string.Equals(r.ConfigId, configId, StringComparison.OrdinalIgnoreCase)).ToList();
            return !records.Any(r => r.Success && r.Code == "ok" && r.Action != "restore")
                && records.Any(r => !r.Success && (r.Code == "hw_locked" || r.Code == "not_applied")
                    && r.Requested is { } requested && MacAddress.IsValidMac(requested.Replace("-", string.Empty))
                    && LinkAddressVerification.IsLocallyAdministeredUnicast(new MacAddress(requested)));
        }

        internal sealed class ProbeInput
        {
            public string Name { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string? HardwareId { get; set; }
            public string? ComponentId { get; set; }
            public string? Provider { get; set; }
            public int? IfType { get; set; }
            public int? PhysicalMedium { get; set; }
            public bool HasNetworkAddressParameter { get; set; }
            public bool WindowsRandomAddresses { get; set; }
            public bool EarlierRefusal { get; set; }
            public bool EarlierSuccess { get; set; }
        }

        internal static ProbeInput FromInterface(NetworkInterface nic) => new ProbeInput
        {
            Description = nic.Description,
            // The kernel debugger and disabled devices have no .NET interface type.
            IfType = nic is KernelDebugNetworkInterface ? null : (int)nic.NetworkInterfaceType
        };

        /// <summary>The decision, separated from the registry reads so it can be tested.</summary>
        internal static AdapterCapability Evaluate(ProbeInput input)
        {
            var result = new AdapterCapability
            {
                Kind = Classify(input),
                DriverOffersNetworkAddress = input.HasNetworkAddressParameter,
                WindowsRandomAddresses = input.WindowsRandomAddresses,
            };

            switch (result.Kind)
            {
                case AdapterKind.Bridge:
                    result.Support = MacChangeSupport.Unsupported;
                    result.Reasons.Add("a Windows network bridge always uses the first bridged adapter's factory address with 02 as its first octet.");
                    return result;
                case AdapterKind.Cellular:
                    result.Support = MacChangeSupport.Unsupported;
                    result.Reasons.Add("mobile broadband adapters take their address from the modem, and Windows offers no supported way to change it.");
                    return result;
                case AdapterKind.WiFiDirect:
                    result.Support = MacChangeSupport.Unsupported;
                    result.Reasons.Add("Windows manages the Wi-Fi Direct adapter for Mobile Hotspot and casting; change the Wi-Fi adapter instead.");
                    return result;
                case AdapterKind.Debug:
                    result.Support = MacChangeSupport.Unsupported;
                    result.Reasons.Add("the kernel debugger adapter is not a real network connection.");
                    return result;
            }

            if (result.Kind == AdapterKind.WiFi)
            {
                result.LocallyAdministeredOnly = true;
                if (IsIntel(input))
                {
                    result.Support = MacChangeSupport.Unlikely;
                    result.Reasons.Add("Intel says its Wi-Fi drivers do not support MAC address changes; use Windows' \"Random hardware addresses\" in Wi-Fi settings instead.");
                }

                if (input.WindowsRandomAddresses)
                {
                    result.Reasons.Add("Windows \"Random hardware addresses\" is on for this adapter. Windows may replace OpenMAC's address, for example once a day.");
                }
            }

            if (input.EarlierRefusal && !input.EarlierSuccess)
            {
                result.Support = MacChangeSupport.Unlikely;
                result.Reasons.Insert(0, "an earlier change on this adapter did not take effect.");
                return result;
            }

            if (result.Support == MacChangeSupport.Unlikely)
            {
                return result;
            }

            if (input.HasNetworkAddressParameter || input.EarlierSuccess)
            {
                result.Support = MacChangeSupport.Supported;
                if (input.HasNetworkAddressParameter)
                {
                    result.Reasons.Add("the driver offers a \"Network Address\" setting.");
                }
            }
            else
            {
                result.Support = result.Kind == AdapterKind.Ethernet ? MacChangeSupport.Likely : MacChangeSupport.Unknown;
                result.Reasons.Add("the driver does not list a \"Network Address\" setting; some drivers accept the change anyway.");
            }

            return result;
        }

        internal static AdapterKind Classify(ProbeInput input)
        {
            var description = input.Description ?? string.Empty;
            if (string.Equals(input.ComponentId, "ms_bridgemp", StringComparison.OrdinalIgnoreCase) || description.IndexOf("Network Bridge", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.Bridge;
            if (description.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0 || (input.HardwareId ?? string.Empty).IndexOf("vwifimp", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.WiFiDirect;
            if (description.IndexOf("Kernel Debug", StringComparison.OrdinalIgnoreCase) >= 0 || (input.HardwareId ?? string.Empty).IndexOf("kdnic", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.Debug;
            if (input.IfType is IfTypeWwanPp or IfTypeWwanPp2 || input.PhysicalMedium == PhysicalMediumWirelessWan)
                return AdapterKind.Cellular;
            if (input.PhysicalMedium == PhysicalMediumBluetooth || description.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.Bluetooth;
            if (input.IfType == IfTypeWifi || input.PhysicalMedium is PhysicalMediumNative80211 or PhysicalMediumWirelessLan
                || description.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) >= 0 || description.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0
                || description.IndexOf("WLAN", StringComparison.OrdinalIgnoreCase) >= 0 || description.IndexOf("802.11", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.WiFi;
            if (input.IfType == IfTypeTunnel || (input.HardwareId ?? string.Empty).StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase)
                || description.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 || description.IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0
                || description.IndexOf("TAP-", StringComparison.OrdinalIgnoreCase) >= 0 || description.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0
                || description.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0)
                return AdapterKind.Virtual;
            if (input.IfType == IfTypeEthernet)
                return AdapterKind.Ethernet;
            return AdapterKind.Other;
        }

        private static bool IsIntel(ProbeInput input)
            => (input.Provider ?? string.Empty).IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0
               || (input.Description ?? string.Empty).StartsWith("Intel", StringComparison.OrdinalIgnoreCase);

        private static bool HasNetworkAddressParameter(RegistryKey? driver)
        {
            using var parameter = driver?.OpenSubKey(@"Ndi\params\NetworkAddress");
            return parameter is not null;
        }

        private static int? ReadInt(RegistryKey? key, string name)
        {
            var value = key?.GetValue(name);
            return value switch
            {
                int number => number,
                string text when int.TryParse(text, out var parsed) => parsed,
                _ => null,
            };
        }

        /// <summary>Windows' per-adapter "Random hardware addresses" switch (WlanSvc RandomMacState, first byte 1 = on).</summary>
        internal static bool ReadWindowsRandomAddresses(string configId)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\WlanSvc\Interfaces\{configId}");
                return key?.GetValue("RandomMacState") is byte[] { Length: > 0 } state && state[0] == 1;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is System.IO.IOException)
            {
                return false;
            }
        }
    }
}
