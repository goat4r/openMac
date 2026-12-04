using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Dzmac.Core.Presets;

namespace Dzmac.Core
{
    internal sealed partial class Ipv6PresetPlan
    {
        private readonly string _adapterId;
        private readonly int _interfaceIndex;
        private readonly IReadOnlyList<(string Label, string Arguments)> _commands;
        private readonly string? _dnsServers;
        private readonly bool _ipv6;

        private Ipv6PresetPlan(string adapterId, int interfaceIndex,
            IReadOnlyList<(string Label, string Arguments)> commands, string? dnsServers, bool ipv6 = true)
        {
            _adapterId = adapterId;
            _interfaceIndex = interfaceIndex;
            _commands = commands;
            _dnsServers = dnsServers;
            _ipv6 = ipv6;
        }

        public int Count => _commands.Count + (_dnsServers is null ? 0 : 1);

        internal IReadOnlyList<(string Label, string Arguments)> Commands => _commands;
        internal string? DnsServers => _dnsServers;

        public static Ipv6PresetPlan ReadAdapterAndPlan(string adapterId, TpfIpv6Settings settings)
        {
            var properties = FindAdapter(adapterId).GetIPProperties();
            var index = GetIpv6Index(properties);
            var addresses = properties.UnicastAddresses
                .Where(item => item.Address.AddressFamily == AddressFamily.InterNetworkV6)
                .Select(item => new TpfIpv6Entry(item.Address, item.PrefixLength))
                .ToArray();
            var gateways = settings is { Included: true, UseDhcp: false, Gateways.Length: > 0 }
                ? ReadDefaultRoutes(index).ToArray()
                : Array.Empty<TpfIpv6Entry>();

            return Prepare(adapterId, index, settings, addresses, gateways);
        }

        private static NetworkInterface FindAdapter(string adapterId, bool ipv6 = true)
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(item => string.Equals(item.Id, adapterId, StringComparison.OrdinalIgnoreCase));
            if (adapter is null || !adapter.Supports(ipv6 ? NetworkInterfaceComponent.IPv6 : NetworkInterfaceComponent.IPv4))
            {
                throw new InvalidOperationException("The selected adapter is unavailable or does not support this IP version.");
            }

            return adapter;
        }

        private static int GetIpv6Index(IPInterfaceProperties properties) =>
            properties.GetIPv6Properties()?.Index ?? throw new InvalidOperationException("Windows has no IPv6 index for this adapter.");

        private static IEnumerable<TpfIpv6Entry> ReadDefaultRoutes(int index, bool staticOnly = false, bool ipv6 = true)
        {
            var family = ipv6 ? "23" : "2";
            var prefix = ipv6 ? "::/0" : "0.0.0.0/0";
            var query = $"SELECT NextHop, RouteMetric FROM MSFT_NetRoute WHERE AddressFamily = {family} AND DestinationPrefix = '{prefix}' "
                + $"AND InterfaceIndex = {index.ToString(CultureInfo.InvariantCulture)}";
            if (staticOnly)
            {
                query += " AND Protocol = 3";
            }

            using var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", query);
            using var result = searcher.Get();
            foreach (ManagementObject route in result)
            {
                using (route)
                {
                    if (IPAddress.TryParse(route["NextHop"] as string, out var hop) && route["RouteMetric"] is ushort metric)
                    {
                        yield return new TpfIpv6Entry(hop, metric);
                    }
                }
            }
        }

        internal static Ipv6PresetPlan Prepare(string adapterId, int index, TpfIpv6Settings settings,
            IReadOnlyList<TpfIpv6Entry> currentAddresses, IReadOnlyList<TpfIpv6Entry> currentGateways)
        {
            ValidateTarget(adapterId, index);
            var commands = new List<(string Label, string Arguments)>();
            if (!settings.Included)
            {
                return new Ipv6PresetPlan(adapterId, index, commands, null);
            }

            var id = index.ToString(CultureInfo.InvariantCulture);
            if (settings.UseDhcp)
            {
                commands.Add(("Enable automatic addressing",
                    $"interface ipv6 set interface interface={id} routerdiscovery=enabled managedaddress=enabled otherstateful=enabled store=persistent"));
                commands.Add(("Start IPv6 router discovery",
                    $"interface ipv6 set interface interface={id} routerdiscovery=enabled store=active"));
            }
            else
            {
                var addresses = settings.Addresses ?? Array.Empty<TpfIpv6Entry>();
                foreach (var address in GetNewEntries(addresses, currentAddresses, index, 128, "address"))
                {
                    commands.Add(("Add IPv6 address", $"interface ipv6 add address interface={id} address={address.Address}/{address.Value.ToString(CultureInfo.InvariantCulture)} store=persistent"));
                }

                var gateways = settings.Gateways ?? Array.Empty<TpfIpv6Entry>();
                foreach (var gateway in GetNewEntries(gateways, currentGateways, index, ushort.MaxValue, "default gateway"))
                {
                    commands.Add(("Add IPv6 default route", $"interface ipv6 add route prefix=::/0 interface={id} nexthop={gateway.Address} metric={gateway.Value.ToString(CultureInfo.InvariantCulture)} store=persistent"));
                }
            }

            string? dnsServers = null;
            if (settings.Dns is { Length: 0 })
            {
                var source = settings.UseDhcp ? "source=dhcp" : "source=static address=none";
                commands.Add(("Set IPv6 DNS source", $"interface ipv6 set dnsservers name={id} {source}"));
            }
            else if (settings.Dns is { Length: > 0 })
            {
                var servers = new List<string>();
                foreach (var text in settings.Dns)
                {
                    if (!IPAddress.TryParse(text, out var server))
                    {
                        throw new InvalidDataException("The preset contains an invalid IPv6 DNS server.");
                    }
                    ValidateAddress(server, index, "DNS server");
                    servers.Add(server.ToString());
                }
                dnsServers = string.Join(",", servers.Distinct(StringComparer.Ordinal));
            }

            return new Ipv6PresetPlan(adapterId, index, commands, dnsServers);
        }

        private static IEnumerable<TpfIpv6Entry> GetNewEntries(IEnumerable<TpfIpv6Entry> entries,
            IReadOnlyList<TpfIpv6Entry> current, int index, int maximum, string label)
        {
            var seen = new Dictionary<IPAddress, int>();
            foreach (var entry in entries)
            {
                ValidateAddress(entry.Address, index, label);
                if (entry.Value < 0 || entry.Value > maximum)
                {
                    throw new InvalidDataException($"The preset contains an invalid IPv6 {label} prefix or metric.");
                }

                var address = WithoutScope(entry.Address);
                if (seen.TryGetValue(address, out var value))
                {
                    if (value != entry.Value)
                    {
                        throw new InvalidDataException($"The preset contains conflicting IPv6 {label} entries.");
                    }
                    continue;
                }
                seen.Add(address, entry.Value);

                var match = current.Where(item => WithoutScope(item.Address).Equals(address)).ToArray();
                if (match.Length == 0)
                {
                    yield return new TpfIpv6Entry(address, entry.Value);
                }
                else if (!match.Any(item => item.Value == entry.Value))
                {
                    throw new InvalidOperationException($"The selected adapter already has IPv6 {label} {address} with a different prefix or metric.");
                }
            }
        }

        private static IPAddress WithoutScope(IPAddress address) =>
            address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId == 0 ? address : new IPAddress(address.GetAddressBytes());

        private static void ValidateAddress(IPAddress address, int index, string label)
        {
            if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.IsIPv6Multicast
                || address.IsIPv4MappedToIPv6 || IPAddress.IsLoopback(address) || WithoutScope(address).Equals(IPAddress.IPv6Any)
                || (address.ScopeId != 0 && (!address.IsIPv6LinkLocal || address.ScopeId != index)))
            {
                throw new InvalidDataException($"The preset contains an unusable IPv6 {label}.");
            }
        }

        public async Task ApplyAsync()
        {
            var completed = 0;
            var label = string.Empty;
            try
            {
                foreach (var command in _commands)
                {
                    label = command.Label;
                    VerifyAdapter();
                    await RunWindowsCommandAsync("netsh.exe", command.Arguments, 15000).ConfigureAwait(false);
                    completed++;
                }

                if (_dnsServers is not null)
                {
                    label = $"Set IPv{(_ipv6 ? "6" : "4")} DNS servers";
                    VerifyAdapter();
                    SetDnsServers(Guid.Parse(_adapterId), _dnsServers, _ipv6);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception || ex is IOException
                || ex is NetworkInformationException || ex is EntryPointNotFoundException || ex is TimeoutException)
            {
                throw new InvalidOperationException($"{label} failed after {completed} of {Count} steps succeeded. {ex.Message}", ex);
            }
        }

        private void VerifyAdapter()
        {
            if (GetInterfaceIndex(FindAdapter(_adapterId, _ipv6).GetIPProperties(), _ipv6) != _interfaceIndex)
            {
                throw new InvalidOperationException("The selected adapter's interface index changed. Retry with the current adapter.");
            }
        }

        public static Task ChangeDhcpLeaseAsync(string adapterId, bool renew)
        {
            var adapter = FindAdapter(adapterId);
            return RunWindowsCommandAsync("ipconfig.exe", MakeDhcpLeaseArguments(adapter.Name, renew), 45000);
        }

        internal static string MakeDhcpLeaseArguments(string name, bool renew)
        {
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("/", StringComparison.Ordinal)
                || name.IndexOfAny(new[] { '"', '*', '?', '\\' }) >= 0 || name.Any(char.IsControl))
            {
                throw new InvalidOperationException("The adapter name cannot be passed as a single DHCPv6 target.");
            }

            return $"{(renew ? "/renew6" : "/release6")} \"{name}\"";
        }

        private static async Task RunWindowsCommandAsync(string program, string arguments, int timeoutMilliseconds)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                },
            };
            if (!process.Start())
            {
                throw new InvalidOperationException($"Windows could not start {program}.");
            }

            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!await Task.Run(() => process.WaitForExit(timeoutMilliseconds)).ConfigureAwait(false))
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
                throw new TimeoutException($"{program} did not return in time. Refresh the adapter to check its settings.");
            }

            var message = ((await output.ConfigureAwait(false)) + " " + (await error.ConfigureAwait(false))).Trim();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(message.Length > 0 ? message : $"{program} exited with code {process.ExitCode}.");
            }
        }

        private static void SetDnsServers(Guid adapterId, string servers, bool ipv6)
        {
            var settings = new DnsInterfaceSettings { Version = 1, Flags = ipv6 ? 0x0003u : 0x0002u, NameServer = servers };
            var result = SetInterfaceDnsSettings(adapterId, ref settings);
            if (result != 0)
            {
                throw new Win32Exception((int)result);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DnsInterfaceSettings
        {
            public uint Version;
            public ulong Flags;
            public string? Domain;
            public string? NameServer;
            public string? SearchList;
            public uint RegistrationEnabled;
            public uint RegisterAdapterName;
            public uint EnableLLMNR;
            public uint QueryAdapterName;
            public string? ProfileNameServer;
        }

        [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint SetInterfaceDnsSettings(Guid adapterId, ref DnsInterfaceSettings settings);
    }
}
