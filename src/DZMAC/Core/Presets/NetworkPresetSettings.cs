using System;
using System.IO;
using System.Linq;
using Dzmac.Properties;

namespace Dzmac.Core.Presets
{
    internal sealed class NetworkPresetSettings
    {
        private readonly TpfNativeIpv4Settings? _ipv4;
        private readonly TpfIpv6Settings? _ipv6;
        private readonly TpfProxySettings? _proxy;
        private readonly string _proxyEndpoint;
        private readonly MacAddress? _customMac;

        private NetworkPresetSettings(TpfNativeIpv4Settings? ipv4, TpfIpv6Settings? ipv6, TpfProxySettings? proxy,
            TpfMacMode macMode, string? customMac, bool allowEmpty)
        {
            RestoreOriginalMac = macMode == TpfMacMode.Original;
            MacMode = macMode;
            _ipv4 = ipv4 is { Included: true } ? ipv4 : null;
            _ipv6 = ipv6 is { Included: true } ? ipv6 : null;
            _proxy = proxy is { Included: true } ? proxy : null;
            _proxyEndpoint = _proxy is { Enabled: true } ? WindowsProxySettings.FormatPresetEndpoint(_proxy.Server, _proxy.Port) : string.Empty;

            if (macMode == TpfMacMode.Custom)
            {
                var normalized = (customMac ?? string.Empty).Replace("-", string.Empty).Replace(":", string.Empty).Trim().ToUpperInvariant();
                if (!MacAddress.IsValidMac(normalized))
                {
                    throw new InvalidDataException("The preset contains an invalid custom MAC address.");
                }
                _customMac = new MacAddress(normalized);
            }

            if (!allowEmpty && macMode == TpfMacMode.Excluded && _ipv4 is null && _ipv6 is null && _proxy is null)
            {
                throw new InvalidDataException("The selected preset has no supported settings to apply.");
            }

            if (_ipv4 is not null)
            {
                ValidateIpv4(_ipv4);
            }
            if (_proxy is { Enabled: true })
            {
                _ = WindowsProxySettings.PrepareChange(new WindowsProxySettings.Snapshot(0, string.Empty), true, _proxyEndpoint);
            }
        }

        internal TpfNativeIpv4Settings? Ipv4 => _ipv4;
        internal TpfIpv6Settings? Ipv6 => _ipv6;
        internal TpfProxySettings? Proxy => _proxy;
        internal string ProxyEndpoint => _proxyEndpoint;
        internal bool RestoreOriginalMac { get; }
        internal TpfMacMode MacMode { get; }

        private bool ChangesMac => MacMode == TpfMacMode.Custom || MacMode == TpfMacMode.Random || MacMode == TpfMacMode.RandomWith02;

        public static NetworkPresetSettings Read(string? path, string name)
        {
            var defaultFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "default.tpf");
            var useBuiltInPresets = path is null && !File.Exists(defaultFile);
            path ??= defaultFile;
            var file = useBuiltInPresets ? TpfDefaults.CreateDefaultFile() : TpfSerializer.Load(path);
            if (file.ParseWarnings.Count > 0)
            {
                throw new InvalidDataException("The preset file could not be read in full.");
            }

            var matching = file.Presets.Where(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matching.Length == 0)
            {
                throw new InvalidDataException($"Preset '{name}' was not found in '{path}'.");
            }
            if (matching.Length != 1)
            {
                throw new InvalidDataException($"More than one preset in '{path}' is named '{name}'.");
            }

            var preset = matching[0];
            return FromPreset(preset, preset.MacMode);
        }

        // The window applies a preset's MAC selection separately, so this path carries only its network settings.
        public static NetworkPresetSettings FromPreset(TpfPreset preset) => FromPreset(preset, TpfMacMode.Excluded);

        internal static NetworkPresetSettings FromPreset(TpfPreset preset, TpfMacMode macMode, bool allowEmpty = false)
        {
            if (preset.NativeRecord is TmacTpfSourceRecord native)
            {
                return new NetworkPresetSettings(preset.EditedNativeIpv4 ?? TmacTpfLayout.ReadIpv4(native),
                    preset.EditedIpv6 ?? TmacTpfLayout.ReadIpv6(native),
                    preset.EditedProxy ?? TmacTpfLayout.ReadProxy(native), macMode, preset.CustomMac, allowEmpty);
            }

            return new NetworkPresetSettings(preset.EditedNativeIpv4 ?? FromCompactIpv4(preset.Ipv4),
                preset.EditedIpv6, preset.EditedProxy, macMode, preset.CustomMac, allowEmpty);
        }

        internal MacAddress? CreateMacTarget(Func<string> randomOui)
        {
            switch (MacMode)
            {
                case TpfMacMode.Custom:
                    return _customMac;
                case TpfMacMode.Random:
                    return MacAddress.GetNewMac(randomOui());
                case TpfMacMode.RandomWith02:
                    return MacAddress.GetNewMac(randomOui()).WithFirstOctet02();
                default:
                    return null;
            }
        }

        private void ApplyMac(NetworkAdapter adapter)
        {
            MacAddress target;
            using (var vendors = new VendorList())
            {
                target = CreateMacTarget(() => vendors.GetRandom().Oui)
                    ?? throw new InvalidOperationException(Resources.CliUpdateMacFailed);
            }

            // Like TMAC, a preset's MAC selection is persistent and keeps the original-address record. It is only
            // stored; the live address changes when the connection restarts (-re).
            adapter.StoreRegistryMacOverride(target);
        }

        public bool Apply(NetworkAdapter adapter)
        {
            if ((RestoreOriginalMac || ChangesMac) && !adapter.CanConfigure)
            {
                throw new InvalidOperationException("The adapter is not available for configuration.");
            }

            var ipv6Plan = _ipv6 is null ? null : Ipv6PresetPlan.ReadAdapterAndPlan(adapter.ConfigId, _ipv6);
            WindowsProxySettings.Snapshot? proxySnapshot = null;
            if (_proxy is not null)
            {
                if (WindowsProxySettings.IsManaged())
                {
                    throw new InvalidOperationException("Windows policy manages the proxy settings.");
                }
                proxySnapshot = WindowsProxySettings.Read();
            }

            if (RestoreOriginalMac && !adapter.ClearRegistryMacOverride(rememberOriginalIfUnchanged: true))
            {
                throw new InvalidOperationException(Resources.CliRestoreOriginalFailed);
            }

            if (ChangesMac)
            {
                ApplyMac(adapter);
            }

            if (_ipv4 is not null)
            {
                ApplyIpv4(adapter, _ipv4);
            }

            ipv6Plan?.ApplyAsync().GetAwaiter().GetResult();

            return _proxy is null || proxySnapshot is not { } current
                || WindowsProxySettings.Save(current, _proxy.Enabled, _proxyEndpoint);
        }

        internal static TpfNativeIpv4Settings? FromCompactIpv4(TpfIpv4Settings? compact)
        {
            if (compact is not { Enabled: true })
            {
                return null;
            }

            return new TpfNativeIpv4Settings
            {
                Included = true,
                UseDhcp = !compact.IsStatic,
                Addresses = compact.IsStatic ? new[] { (compact.Address, compact.SubnetMask) } : null,
                Gateways = compact.IsStatic && compact.GatewayEnabled
                    ? new[] { (compact.DefaultGateway, compact.GatewayMetric) }
                    : null,
                Dns = compact.DnsEnabled ? new[] { compact.PrimaryDnsServer } : null,
            };
        }

        private static void ValidateIpv4(TpfNativeIpv4Settings settings)
        {
            if (!settings.UseDhcp && settings.Addresses?.Any(entry => !IpAddressValidator.TryValidateIpv4Address(entry.Address, out _)
                || !IpAddressValidator.TryValidateIpv4SubnetMask(entry.Mask, out _)) == true)
            {
                throw new InvalidDataException("The preset contains an invalid IPv4 address or subnet mask.");
            }
            if (!settings.UseDhcp && settings.Gateways?.Any(entry => !IpAddressValidator.TryValidateIpv4Address(entry.Address, out _)
                || entry.Metric < 0 || entry.Metric > ushort.MaxValue) == true)
            {
                throw new InvalidDataException("The preset contains an invalid IPv4 gateway or metric.");
            }
            if (settings.Dns?.Any(address => !IpAddressValidator.TryValidateIpv4Address(address, out _)) == true)
            {
                throw new InvalidDataException("The preset contains an invalid IPv4 DNS server.");
            }
        }

        internal static (string Address, string Mask)[]? StaticAddresses(TpfNativeIpv4Settings settings)
            => !settings.UseDhcp && settings.Addresses is { Length: > 0 } ? settings.Addresses : null;

        internal static (string Address, int Metric)[]? StaticGateways(TpfNativeIpv4Settings settings)
            => !settings.UseDhcp && settings.Gateways is { Length: > 0 } ? settings.Gateways : null;

        private static void ApplyIpv4(NetworkAdapter adapter, TpfNativeIpv4Settings settings)
        {
            if (settings.UseDhcp && !adapter.TryDhcpEnable())
            {
                throw new InvalidOperationException(Resources.CliEnableDhcpFailed);
            }
            if (StaticAddresses(settings) is { } addresses
                && !adapter.TrySetIPv4Addresses(addresses.Select(entry => entry.Address).ToArray(), addresses.Select(entry => entry.Mask).ToArray()))
            {
                throw new InvalidOperationException(Resources.CliSetIpv4Failed);
            }
            if (StaticGateways(settings) is { } gateways
                && !adapter.TrySetIPv4Gateways(gateways.Select(entry => entry.Address).ToArray(), gateways.Select(entry => entry.Metric).ToArray()))
            {
                throw new InvalidOperationException(Resources.CliSetGatewayFailed);
            }
            if (settings.Dns is { } servers && !RetryWhileStarting(() => adapter.TrySetIPv4DnsServers(servers)))
            {
                throw new InvalidOperationException(Resources.CliSetDnsFailed);
            }
        }

        // A connection that -en has just enabled can accept its address before Windows accepts its DNS servers.
        internal static bool RetryWhileStarting(Func<bool> action, int attempts = 20, int delayMs = 500)
        {
            for (var attempt = 1; ; attempt++)
            {
                if (action())
                {
                    return true;
                }

                if (attempt >= attempts)
                {
                    return false;
                }

                System.Threading.Thread.Sleep(delayMs);
            }
        }
    }
}
