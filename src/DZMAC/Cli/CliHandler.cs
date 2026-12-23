using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Dzmac.Core;
using Dzmac.Core.Presets;
using Dzmac.Properties;

namespace Dzmac.Cli
{
    internal static class CliHandler
    {
        public static int Run(string[] args)
        {
            try
            {
                if (args.Length == 0 || HasFlag(args, "--help") || HasFlag(args, "-help"))
                {
                    ShowHelp();
                    return 0;
                }

                if (HasFlag(args, "-list"))
                {
                    return ListAdapters();
                }

                if (NamesConnection(args))
                {
                    RecordOriginalAddresses();
                }

                if (!TryParse(args, out var options, out var parseError))
                {
                    return ExitWithError(parseError);
                }

                if (options is null)
                {
                    return ExitWithError("Failed to parse command-line arguments.");
                }

                if (string.IsNullOrWhiteSpace(options.ConnectionName))
                {
                    if (options.ProxyEndpoint is { } standaloneProxy)
                    {
                        ApplyProxy(standaloneProxy);
                        return 0;
                    }

                    return ExitWithError(Resources.CliMissingConnectionName);
                }

                var preset = options.PresetName is { } presetName
                    ? NetworkPresetSettings.Read(options.PresetFile, presetName)
                    : null;
                var enabledForPreset = false;
                if (!TryGetAdapter(options.ConnectionName, out var adapter))
                {
                    if (!options.EnableAdapter || !TryEnableDisabledAdapterByName(options.ConnectionName!))
                    {
                        return ExitWithError($"Network connection '{options.ConnectionName}' was not found.");
                    }

                    if (preset is null)
                    {
                        return 0;
                    }

                    enabledForPreset = true;
                    if (!TryGetAdapter(options.ConnectionName, out adapter))
                    {
                        return ExitWithError($"Network connection '{options.ConnectionName}' is not available for the preset after enabling it.");
                    }
                }

                using (adapter)
                {
                    if (preset is not null)
                    {
                        if (options.EnableAdapter && !enabledForPreset && !adapter.Enabled)
                        {
                            if (!adapter.TryEnableAdapter())
                            {
                                return ExitWithError(Resources.CliEnableAdapterFailed);
                            }
                            enabledForPreset = true;
                        }

                        if (!preset.Apply(adapter))
                        {
                            Console.Error.WriteLine("Windows saved the proxy, but other WinINet applications could not be notified.");
                        }
                        return RunAdapterStateOptions(adapter, options, enabledForPreset);
                    }

                    if (options.HasIpv6 || options.ProxyEndpoint is not null)
                    {
                        var ipv4Result = RunIpv4Options(adapter, options);
                        if (ipv4Result != 0)
                        {
                            return ipv4Result;
                        }

                        ApplyAdditionalNetworkSettings(adapter, options);
                        return 0;
                    }

                    return RunAdapterOptions(adapter, options);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 2;
            }
        }

        // Reuse the existing address, mask, metric and DHCP validation without re-parsing
        // adapter names or running the legacy command's startup side effects.
        internal static Action<NetworkAdapter> ParseNetworkChange(string flag, string? value)
        {
            var args = value == null ? new[] { "-n", "adapter", flag } : new[] { "-n", "adapter", flag, value };
            if (!TryParse(args, out var options, out var reason))
                throw new Commands.UsageException(reason);
            return adapter =>
            {
                if (RunIpv4Options(adapter, options, message => throw new InvalidOperationException(message)) != 0)
                    throw new InvalidOperationException("Windows could not apply the IPv4 configuration.");
                ApplyAdditionalNetworkSettings(adapter, options);
            };
        }

        private static void ApplyAdditionalNetworkSettings(NetworkAdapter adapter, CliOptions options)
        {
            var ipv6 = options.Ipv6;
            if (ipv6.Included)
            {
                Ipv6PresetPlan.ReadAdapterAndPlan(adapter.ConfigId, ipv6).ApplyAsync().GetAwaiter().GetResult();
            }

            if (options.ReleaseDhcpV6)
            {
                Ipv6PresetPlan.ChangeDhcpLeaseAsync(adapter.ConfigId, renew: false).GetAwaiter().GetResult();
            }

            if (options.RenewDhcpV6)
            {
                Ipv6PresetPlan.ChangeDhcpLeaseAsync(adapter.ConfigId, renew: true).GetAwaiter().GetResult();
            }

            if (options.ProxyEndpoint is { } endpoint)
            {
                ApplyProxy(endpoint);
            }
        }

        private static void ApplyProxy(string endpoint)
        {
            var current = WindowsProxySettings.Read();
            if (!WindowsProxySettings.Save(current, enabled: endpoint.Length != 0, endpoint))
            {
                Console.Error.WriteLine("Windows saved the proxy, but other WinINet applications could not be notified.");
            }
        }

        private static int RunAdapterOptions(NetworkAdapter adapter, CliOptions options)
        {
            var storedOverride = false;
            MacAddress? storedMac = null;
            var removedOverride = adapter.ActiveMacAddress;
            using (var vendorManager = new VendorList())
            {
                if (options.RestoreOriginalRecord && !adapter.TryRestoreOriginalRecord())
                {
                    return ExitWithError(Resources.CliRestoreOriginalFailed);
                }

                if (options.MacOperation is not null)
                {
                    var mac = ResolveMac(options.MacOperation, vendorManager);
                    if (!options.MacOperation.IsNonPersistent)
                    {
                        // Like TMAC, -m, -r and -r02 only store the override. The live address changes when the
                        // connection restarts, which -re does in this same run.
                        adapter.StoreRegistryMacOverride(mac);
                        storedOverride = true;
                        storedMac = mac;
                    }
                    else if (mac is null)
                    {
                        // TMAC's bare -nm removes the override and restarts the connection, keeping the original record.
                        adapter.StoreRegistryMacOverride(null);
                        if (!adapter.TryDisableAdapter() || !adapter.TryEnableAdapter())
                        {
                            return ExitWithError(Resources.CliUpdateMacFailed);
                        }
                    }
                    else
                    {
                        var progress = new Progress<string>(Console.WriteLine);
                        // Only the 02 options may substitute a compatible locally administered first octet.
                        var (success, message) = MacRotationService.TryRotateMac(adapter, mac, persistOriginalRecord: false, progress,
                            allowCompatiblePrefixRetry: options.MacOperation.Force02);
                        if (!success)
                        {
                            return ExitWithError(string.IsNullOrWhiteSpace(message) ? Resources.CliUpdateMacFailed : message);
                        }
                    }
                }
            }

            var ipv4Result = RunIpv4Options(adapter, options);
            if (ipv4Result != 0)
            {
                return ipv4Result;
            }

            var stateResult = RunAdapterStateOptions(adapter, options);
            return stateResult == 0 && storedOverride && options.ResetAdapter
                ? VerifyRestartedAddress(adapter.Name, storedMac, removedOverride, adapter.GetLiveLinkAddress, Console.Error,
                    ignoredLocalAddress: AdapterCapabilities.IgnoredLocalAddress(adapter.ConfigId))
                : stateResult;
        }

        /// <summary>
        ///     After -re restarts the connection for a stored -m, -r or -r02 change, reports the address the connection
        ///     actually uses. TMAC reported success even when the driver ignored the address, which is how Wi-Fi
        ///     adapters commonly fail; OpenMAC exits 1 instead.
        /// </summary>
        internal static int VerifyRestartedAddress(string name, MacAddress? requested, MacAddress? removedOverride,
            Func<MacAddress?> readLiveAddress, System.IO.TextWriter error, Action<int>? sleep = null, bool ignoredLocalAddress = false)
        {
            if (requested is not null)
            {
                var live = LinkAddressVerification.WaitForAddress(requested, readLiveAddress, sleep: sleep);
                if (live is null)
                {
                    error.WriteLine(string.Format(Resources.CliMacChangeUnconfirmed, name));
                    return 0;
                }

                if (live.Equals(requested))
                {
                    return 0;
                }

                var hint = ignoredLocalAddress || LinkAddressVerification.IsLocallyAdministeredUnicast(requested) ? string.Empty : Resources.CliMacChangeWifiHint;
                error.WriteLine(string.Format(Resources.CliMacChangeNotApplied, name,
                    live.ToString(MacAddress.MacDelimiter.Dash), requested.ToString(MacAddress.MacDelimiter.Dash)) + hint);
                return 1;
            }

            var (outcome, address) = LinkAddressVerification.WaitForRestore(removedOverride, readLiveAddress, sleep: sleep);
            switch (outcome)
            {
                case RestoreOutcome.StillChanged:
                    error.WriteLine(string.Format(Resources.CliMacRestoreNotApplied, name, address!.ToString(MacAddress.MacDelimiter.Dash)));
                    return 1;
                case RestoreOutcome.Unconfirmed:
                    error.WriteLine(string.Format(Resources.CliMacChangeUnconfirmed, name));
                    return 0;
                default:
                    return 0;
            }
        }

        private static int RunIpv4Options(NetworkAdapter adapter, CliOptions options, Func<string, int>? fail = null)
        {
            fail ??= ExitWithError;
            if (options.EnableDhcpV4 && !adapter.TryDhcpEnable())
            {
                return fail(Resources.CliEnableDhcpFailed);
            }

            if (options.Ipv4Addresses.Count > 0 && !adapter.TrySetIPv4Addresses(options.Ipv4Addresses.Select(x => x.Address).ToArray(), options.Ipv4Addresses.Select(x => x.SubnetMask).ToArray()))
            {
                return fail(Resources.CliSetIpv4Failed);
            }

            if (options.Ipv4Gateways.Count > 0 && !adapter.TrySetIPv4Gateways(options.Ipv4Gateways.Select(x => x.Address).ToArray(), options.Ipv4Gateways.Select(x => x.Metric).ToArray()))
            {
                return fail(Resources.CliSetGatewayFailed);
            }

            if (options.Ipv4DnsServers.Count > 0 && !adapter.TrySetIPv4DnsServers(options.Ipv4DnsServers.ToArray()))
            {
                return fail(Resources.CliSetDnsFailed);
            }

            if (options.ReleaseDhcpV4 && !adapter.TryDhcpRelease(out var releaseMessage))
            {
                return fail($"Failed to release DHCPv4 lease. {releaseMessage}");
            }

            if (options.RenewDhcpV4 && !adapter.TryDhcpRenew(out var renewMessage))
            {
                return fail($"Failed to renew DHCPv4 lease. {renewMessage}");
            }

            return 0;
        }

        private static int RunAdapterStateOptions(NetworkAdapter adapter, CliOptions options, bool enabledForPreset = false)
        {
            if (options.DisableAdapter && !adapter.TryDisableAdapter())
            {
                return ExitWithError(Resources.CliDisableAdapterFailed);
            }

            if (options.EnableAdapter && (!enabledForPreset || options.DisableAdapter) && !adapter.TryEnableAdapter())
            {
                return ExitWithError(Resources.CliEnableAdapterFailed);
            }

            if (options.ResetAdapter && (!adapter.TryDisableAdapter() || !adapter.TryEnableAdapter()))
            {
                return ExitWithError(Resources.CliResetAdapterFailed);
            }

            return 0;
        }

        private static int ExitWithError(string message)
        {
            Console.Error.WriteLine(message);
            return 1;
        }

        // TMAC lists the connections whenever a command names one, writing each missing original-address record
        // before it validates the rest of the command. A failed command therefore still leaves the records.
        internal static bool NamesConnection(IReadOnlyList<string> args)
        {
            for (var i = 0; i + 1 < args.Count; i++)
            {
                if (string.Equals(args[i], "-n", StringComparison.OrdinalIgnoreCase)
                    && !args[i + 1].StartsWith("-", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RecordOriginalAddresses() => _ = NetworkAdapterFactory.RecordMissingOriginalAddresses();

        private static bool HasFlag(IEnumerable<string> args, string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        private static MacAddress? ResolveMac(MacOperation macOperation, VendorList manager)
        {
            if (macOperation.IsRestore)
            {
                return null;
            }

            MacAddress mac;
            if (macOperation.IsRandom)
            {
                if (manager.IsEmpty)
                {
                    throw new DzmacException("Vendor list is empty. Download the OUI list first by running the GUI application and using Help > Update OUI List.");
                }

                var vendor = manager.GetRandom();
                mac = MacAddress.GetNewMac(vendor.Oui);
            }
            else
            {
                mac = new MacAddress(macOperation.MacAddress);
            }

            if (macOperation.Force02)
            {
                mac = mac.WithFirstOctet02();
            }

            return mac;
        }

        private static void ShowHelp() => Console.WriteLine(CommandLineHelpContent.Text);

        private static int ListAdapters()
        {
            foreach (var adapter in NetworkAdapterFactory.GetNetworkAdapters())
            {
                using (adapter)
                {
                    var mac = adapter.ActiveMacAddress?.ToString() ?? adapter.OriginalMacAddress.ToString();
                    Console.WriteLine($"{adapter.Name}\t{mac}\t{adapter.DeviceDescription}");
                }
            }

            return 0;
        }

        private static bool TryGetAdapter(string? connectionName, out NetworkAdapter adapter)
        {
            if (string.IsNullOrWhiteSpace(connectionName))
            {
                adapter = null!;
                return false;
            }

            adapter = NetworkAdapterFactory.GetNetworkAdapters()
                .FirstOrDefault(a => string.Equals(a.Name, connectionName, StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(a.DeviceDescription, connectionName, StringComparison.OrdinalIgnoreCase));
            return adapter is not null;
        }

        private static bool TryEnableDisabledAdapterByName(string connectionName)
        {
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT * FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL");
                foreach (var obj in searcher.Get().Cast<System.Management.ManagementObject>())
                {
                    using (obj)
                    {
                        var netId = obj["NetConnectionID"] as string;
                        var name = obj["Name"] as string;
                        if (string.Equals(netId, connectionName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(name, connectionName, StringComparison.OrdinalIgnoreCase))
                        {
                            var result = obj.InvokeMethod("Enable", null);
                            return result is uint code && code == 0;
                        }
                    }
                }
            }
            catch
            {
                // Fall through to standard not-found error.
            }

            return false;
        }

        private static bool TryParse(IReadOnlyList<string> args, out CliOptions options, out string error)
        {
            options = new CliOptions();
            error = string.Empty;
            var macOptionSeen = false;

            for (var i = 0; i < args.Count; i++)
            {
                var token = args[i];
                var normalizedToken = token.ToLowerInvariant();

                switch (normalizedToken)
                {
                    case "-n":
                        if (!TryReadValue(args, ref i, out var name, out error))
                        {
                            return false;
                        }

                        options.ConnectionName = name;
                        break;

                    case "-m":
                        if (!TrySetMacOperation(args, ref i, ref macOptionSeen, options, force02: false, nonPersistent: false, out error))
                        {
                            return false;
                        }

                        break;

                    case "-nm":
                        if (!TrySetMacOperation(args, ref i, ref macOptionSeen, options, force02: false, nonPersistent: true, out error))
                        {
                            return false;
                        }

                        break;

                    case "-r":
                        if (macOptionSeen)
                        {
                            error = Resources.CliDuplicateMacOption;
                            return false;
                        }

                        options.MacOperation = new MacOperation(isRandom: true, force02: false, nonPersistent: false);
                        macOptionSeen = true;
                        break;

                    case "-nr":
                        if (macOptionSeen)
                        {
                            error = Resources.CliDuplicateMacOption;
                            return false;
                        }

                        options.MacOperation = new MacOperation(isRandom: true, force02: false, nonPersistent: true);
                        macOptionSeen = true;
                        break;

                    case "-r02":
                        if (macOptionSeen)
                        {
                            error = Resources.CliDuplicateMacOption;
                            return false;
                        }

                        options.MacOperation = new MacOperation(isRandom: true, force02: true, nonPersistent: false);
                        macOptionSeen = true;
                        break;

                    case "-nr02":
                        if (macOptionSeen)
                        {
                            error = Resources.CliDuplicateMacOption;
                            return false;
                        }

                        options.MacOperation = new MacOperation(isRandom: true, force02: true, nonPersistent: true);
                        macOptionSeen = true;
                        break;

                    case "-i":
                        if (!TryReadValue(args, ref i, out var ipv4, out error))
                        {
                            return false;
                        }

                        if (!TryParseIpv4Addresses(ipv4, out var addresses, out error))
                        {
                            return false;
                        }

                        options.Ipv4Addresses.AddRange(addresses);
                        break;

                    case "-g":
                        if (!TryReadValue(args, ref i, out var gateways, out error))
                        {
                            return false;
                        }

                        if (!TryParseIpv4Gateways(gateways, out var parsedGateways, out error))
                        {
                            return false;
                        }

                        options.Ipv4Gateways.AddRange(parsedGateways);
                        break;

                    case "-d":
                        if (!TryReadValue(args, ref i, out var dns, out error))
                        {
                            return false;
                        }

                        var dnsServers = dns.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        if (dnsServers.Count == 0)
                        {
                            error = Resources.CliInvalidDnsValue;
                            return false;
                        }

                        foreach (var dnsServer in dnsServers)
                        {
                            if (!IpAddressValidator.TryValidateIpv4Address(dnsServer, out var normalizedDns))
                            {
                                error = $"Invalid DNS server '{dnsServer}'. Expected an IPv4 address.";
                                return false;
                            }

                            options.Ipv4DnsServers.Add(normalizedDns);
                        }

                        break;

                    case "-h":
                        options.EnableDhcpV4 = true;
                        break;

                    case "-rl":
                        options.ReleaseDhcpV4 = true;
                        break;

                    case "-rn":
                        options.RenewDhcpV4 = true;
                        break;

                    case "-re":
                        options.ResetAdapter = true;
                        break;

                    case "-di":
                        options.DisableAdapter = true;
                        break;

                    case "-en":
                        options.EnableAdapter = true;
                        break;

                    case "-ro":
                        options.RestoreOriginalRecord = true;
                        break;

                    case "-s":
                        // CLI output is written to the console. No popup messages are shown.
                        break;

                    case "-i6":
                    case "-g6":
                        var isAddress = normalizedToken == "-i6";
                        if (!TryReadValue(args, ref i, out var ipv6Entries, out error)
                            || !TryParseIpv6Entries(ipv6Entries, isAddress, out var entries, out error))
                        {
                            return false;
                        }
                        if (isAddress)
                        {
                            options.Ipv6.Addresses = (options.Ipv6.Addresses ?? Array.Empty<TpfIpv6Entry>()).Concat(entries).ToArray();
                        }
                        else
                        {
                            options.Ipv6.Gateways = (options.Ipv6.Gateways ?? Array.Empty<TpfIpv6Entry>()).Concat(entries).ToArray();
                        }
                        options.Ipv6.Included = true;
                        break;

                    case "-d6":
                        if (!TryReadValue(args, ref i, out var ipv6Dns, out error))
                        {
                            return false;
                        }

                        var servers = ipv6Dns.Split(',').Select(entry => entry.Trim()).ToArray();
                        if (servers.Any(server => !IsIpv6Address(server, out _)))
                        {
                            error = "The -d6 option requires a comma-separated list of IPv6 DNS servers.";
                            return false;
                        }

                        options.Ipv6.Dns = (options.Ipv6.Dns ?? Array.Empty<string>()).Concat(servers).ToArray();
                        options.Ipv6.Included = true;
                        break;

                    case "-h6":
                        options.Ipv6.Included = true;
                        options.Ipv6.UseDhcp = true;
                        break;

                    case "-rl6":
                        options.ReleaseDhcpV6 = true;
                        break;

                    case "-rn6":
                        options.RenewDhcpV6 = true;
                        break;

                    case "-pxy":
                        if (!TryReadOptionalValue(args, ref i, out var proxy))
                        {
                            options.ProxyEndpoint = string.Empty;
                            break;
                        }
                        if (!TryParseProxy(proxy, out var endpoint))
                        {
                            error = "Supply an IPv4 address and port to enable the proxy, or use -pxy alone to disable it.";
                            return false;
                        }
                        options.ProxyEndpoint = endpoint;
                        break;

                    case "-f":
                    case "-p":
                        if (!TryReadValue(args, ref i, out var selection, out error))
                        {
                            return false;
                        }

                        if (string.IsNullOrWhiteSpace(selection))
                        {
                            error = $"Missing value for option '{token}'.";
                            return false;
                        }

                        if (normalizedToken == "-f")
                        {
                            options.PresetFile = selection;
                        }
                        else
                        {
                            options.PresetName = selection;
                        }
                        break;

                    default:
                        error = $"Unknown option: {token}";
                        return false;
                }
            }

            if (options.ProxyEndpoint is not null && string.IsNullOrWhiteSpace(options.ConnectionName)
                && (options.PresetName is not null || options.HasIpv4 || options.HasIpv6 || options.HasMacOrAdapterState))
            {
                error = Resources.CliMissingConnectionName;
                return false;
            }

            if (options.PresetName is not null)
            {
                return true;
            }

            if (options.Ipv6.UseDhcp && (options.Ipv6.Addresses is not null || options.Ipv6.Gateways is not null))
            {
                error = "Choose DHCPv6 or specify static IPv6 addresses and gateways.";
                return false;
            }

            if ((options.HasIpv6 || options.ProxyEndpoint is not null) && options.HasMacOrAdapterState)
            {
                error = "Run IPv6 and proxy settings separately from MAC and adapter state operations.";
                return false;
            }

            return true;
        }

        private static bool TryParseIpv6Entries(string input, bool isAddress, out List<TpfIpv6Entry> items, out string error)
        {
            items = new List<TpfIpv6Entry>();
            error = string.Empty;

            var maximum = isAddress ? 128 : ushort.MaxValue;
            foreach (var entry in input.Split(','))
            {
                var fields = entry.Split('/');
                if (fields.Length != 2 || !IsIpv6Address(fields[0], out var address)
                    || !int.TryParse(fields[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                    || value > maximum)
                {
                    var format = isAddress ? "IPv6 address/prefix length (0 to 128)" : "IPv6 gateway/metric (0 to 65535)";
                    error = $"Invalid entry '{entry}'. Expected {format}.";
                    return false;
                }

                items.Add(new TpfIpv6Entry(address, value));
            }
            return true;
        }

        private static bool IsIpv6Address(string text, out IPAddress address)
        {
            return IPAddress.TryParse(text.Trim(), out address) && address.AddressFamily == AddressFamily.InterNetworkV6
                && !address.IsIPv6Multicast && !address.IsIPv4MappedToIPv6 && !IPAddress.IsLoopback(address)
                && !address.Equals(IPAddress.IPv6Any);
        }

        private static bool TryParseProxy(string text, out string endpoint)
        {
            endpoint = string.Empty;
            var parts = text.Trim().Split(':');
            if (parts.Length != 2 || !IpAddressValidator.TryValidateIpv4Address(parts[0], out var address)
                || !ushort.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port == 0)
            {
                return false;
            }
            endpoint = WindowsProxySettings.FormatPresetEndpoint(address, port);
            return true;
        }

        private static bool TryParseIpv4Addresses(string input, out List<Ipv4AddressSpec> items, out string error)
        {
            items = new List<Ipv4AddressSpec>();
            error = string.Empty;

            foreach (var entry in input.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split('/');
                if (parts.Length != 2)
                {
                    error = $"Invalid -i value '{entry}'. Expected ip/subnet format.";
                    return false;
                }

                var ipText = parts[0].Trim();
                var subnetText = parts[1].Trim();

                if (!IpAddressValidator.TryValidateIpv4Address(ipText, out var normalizedIp))
                {
                    error = $"Invalid IPv4 address '{ipText}'.";
                    return false;
                }

                if (!IpAddressValidator.TryValidateIpv4SubnetMask(subnetText, out var normalizedSubnet))
                {
                    error = $"Invalid subnet mask '{subnetText}'.";
                    return false;
                }

                items.Add(new Ipv4AddressSpec(normalizedIp, normalizedSubnet));
            }

            return true;
        }

        private static bool TryParseIpv4Gateways(string input, out List<Ipv4GatewaySpec> items, out string error)
        {
            items = new List<Ipv4GatewaySpec>();
            error = string.Empty;

            foreach (var entry in input.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split('/');
                if (parts.Length != 2)
                {
                    error = $"Invalid -g value '{entry}'. Expected gateway/metric format.";
                    return false;
                }

                if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var metric) || metric < 0)
                {
                    error = $"Invalid gateway metric in '{entry}'.";
                    return false;
                }

                var gatewayText = parts[0].Trim();
                if (!IpAddressValidator.TryValidateIpv4Address(gatewayText, out var normalizedGateway))
                {
                    error = $"Invalid gateway IPv4 address '{gatewayText}'.";
                    return false;
                }

                items.Add(new Ipv4GatewaySpec(normalizedGateway, metric));
            }

            return true;
        }

        private static bool TryReadOptionalValue(IReadOnlyList<string> args, ref int index, out string value)
        {
            value = string.Empty;
            if (index + 1 >= args.Count)
            {
                return false;
            }

            var candidate = args[index + 1];
            if (candidate.StartsWith("-", StringComparison.Ordinal))
            {
                return false;
            }

            index++;
            value = candidate;
            return true;
        }

        private static bool TryReadValue(IReadOnlyList<string> args, ref int index, out string value, out string error)
        {
            value = string.Empty;
            error = string.Empty;

            if (index + 1 >= args.Count || args[index + 1].StartsWith("-", StringComparison.Ordinal))
            {
                error = $"Missing value for option '{args[index]}'.";
                return false;
            }

            value = args[++index];
            return true;
        }

        private static bool TrySetMacOperation(IReadOnlyList<string> args, ref int index, ref bool macOptionSeen, CliOptions options, bool force02, bool nonPersistent, out string error)
        {
            error = string.Empty;
            if (macOptionSeen)
            {
                error = Resources.CliDuplicateMacOption;
                return false;
            }

            options.MacOperation = TryReadOptionalValue(args, ref index, out var macAddress)
                ? new MacOperation(macAddress, force02, nonPersistent)
                : new MacOperation(string.Empty, force02, nonPersistent);

            macOptionSeen = true;
            return true;
        }

        private sealed class CliOptions
        {
            public string? ConnectionName { get; set; }
            public bool DisableAdapter { get; set; }
            public bool EnableAdapter { get; set; }
            public bool EnableDhcpV4 { get; set; }
            public List<Ipv4AddressSpec> Ipv4Addresses { get; } = new List<Ipv4AddressSpec>();
            public List<string> Ipv4DnsServers { get; } = new List<string>();
            public List<Ipv4GatewaySpec> Ipv4Gateways { get; } = new List<Ipv4GatewaySpec>();
            public TpfIpv6Settings Ipv6 { get; } = new TpfIpv6Settings();
            public bool HasIpv6 => Ipv6.Included || ReleaseDhcpV6 || RenewDhcpV6;
            public bool HasMacOrAdapterState => MacOperation is not null || RestoreOriginalRecord
                || DisableAdapter || EnableAdapter || ResetAdapter;
            public bool HasIpv4 => EnableDhcpV4 || ReleaseDhcpV4 || RenewDhcpV4
                || Ipv4Addresses.Count != 0 || Ipv4Gateways.Count != 0 || Ipv4DnsServers.Count != 0;
            public MacOperation? MacOperation { get; set; }
            public string? ProxyEndpoint { get; set; }
            public bool ReleaseDhcpV6 { get; set; }
            public bool RenewDhcpV6 { get; set; }
            public bool ReleaseDhcpV4 { get; set; }
            public bool RenewDhcpV4 { get; set; }
            public bool ResetAdapter { get; set; }
            public bool RestoreOriginalRecord { get; set; }
            public string? PresetFile { get; set; }
            public string? PresetName { get; set; }
        }

        private sealed class Ipv4AddressSpec
        {
            public Ipv4AddressSpec(string address, string subnetMask)
            {
                Address = address;
                SubnetMask = subnetMask;
            }

            public string Address { get; }
            public string SubnetMask { get; }
        }

        private sealed class Ipv4GatewaySpec
        {
            public Ipv4GatewaySpec(string address, int metric)
            {
                Address = address;
                Metric = metric;
            }

            public string Address { get; }
            public int Metric { get; }
        }

        private sealed class MacOperation
        {
            public MacOperation(string macAddress, bool force02, bool nonPersistent)
            {
                MacAddress = macAddress;
                Force02 = force02;
                IsNonPersistent = nonPersistent;
            }

            public MacOperation(bool isRandom, bool force02, bool nonPersistent)
            {
                IsRandom = isRandom;
                Force02 = force02;
                IsNonPersistent = nonPersistent;
            }

            public bool Force02 { get; }
            public bool IsNonPersistent { get; }
            public bool IsRandom { get; }
            public bool IsRestore => !IsRandom && string.IsNullOrWhiteSpace(MacAddress);
            public string? MacAddress { get; } = null;
        }
    }
}
