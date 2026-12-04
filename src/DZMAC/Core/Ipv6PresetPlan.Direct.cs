using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Dzmac.Core.Presets;

namespace Dzmac.Core
{
    internal enum IpSetting
    {
        Address,
        Gateway,
        DnsServer,
    }

    internal enum IpEdit
    {
        Add,
        Remove,
        MoveUp,
        MoveDown,
    }

    internal sealed partial class Ipv6PresetPlan
    {
        public static Ipv6PresetPlan ReadAdapterAndPlanEdit(string adapterId, IpSetting setting, IpEdit edit, IPAddress address, int value, bool ipv6)
        {
            if (ipv6 && edit == IpEdit.Add && setting is IpSetting.Address or IpSetting.Gateway)
            {
                var request = new TpfIpv6Settings { Included = true };
                if (setting == IpSetting.Address)
                {
                    request.Addresses = new[] { new TpfIpv6Entry(address, value) };
                }
                else
                {
                    request.Gateways = new[] { new TpfIpv6Entry(address, value) };
                }
                return ReadAdapterAndPlan(adapterId, request);
            }

            var properties = FindAdapter(adapterId, ipv6).GetIPProperties();
            var index = GetInterfaceIndex(properties, ipv6);
            var family = ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
            ValidateTarget(adapterId, index);
            ValidateDirectAddress(address, index, ipv6);
            if (setting == IpSetting.DnsServer)
            {
                var servers = properties.DnsAddresses.Where(item => item.AddressFamily == family);
                return PrepareDnsEdit(adapterId, index, servers, address, edit, ipv6);
            }

            if (!ipv6 && edit == IpEdit.Add)
            {
                var current = setting == IpSetting.Address
                    ? properties.UnicastAddresses.Where(item => item.Address.AddressFamily == family).Select(item => (item.Address, item.PrefixLength))
                    : ReadDefaultRoutes(index, ipv6: false).Select(item => (item.Address, item.Value));
                return PrepareIpv4Add(adapterId, index, setting, current, address, value);
            }

            if (edit != IpEdit.Remove)
            {
                throw new InvalidOperationException("Only DNS server entries can be reordered.");
            }

            var eligible = setting == IpSetting.Address
                ? properties.UnicastAddresses.Where(item => item.PrefixOrigin == PrefixOrigin.Manual).Select(item => item.Address)
                : ReadDefaultRoutes(index, staticOnly: true, ipv6: ipv6).Select(item => item.Address);
            return PrepareRemoval(adapterId, index, setting, eligible, address, ipv6);
        }

        public static Ipv6PresetPlan ReadAdapterAndPlanDhcpMode(string adapterId, bool enabled)
        {
            var index = GetIpv6Index(FindAdapter(adapterId).GetIPProperties());
            if (enabled)
            {
                return Prepare(adapterId, index, new TpfIpv6Settings { Included = true, UseDhcp = true },
                    Array.Empty<TpfIpv6Entry>(), Array.Empty<TpfIpv6Entry>());
            }

            ValidateTarget(adapterId, index);
            return new Ipv6PresetPlan(adapterId, index,
                new[] { ("Disable DHCPv6 addressing", $"interface ipv6 set interface interface={index.ToString(CultureInfo.InvariantCulture)} managedaddress=disabled otherstateful=disabled store=persistent") },
                null);
        }

        internal static Ipv6PresetPlan PrepareRemoval(string adapterId, int index, IpSetting setting,
            IEnumerable<IPAddress> manualEntries, IPAddress address, bool ipv6 = true)
        {
            ValidateTarget(adapterId, index);
            ValidateDirectAddress(address, index, ipv6);
            var key = WithoutScope(address);
            if (!manualEntries.Any(item => WithoutScope(item).Equals(key)))
            {
                throw new InvalidOperationException("The selected entry is unavailable or configured automatically.");
            }

            var id = index.ToString(CultureInfo.InvariantCulture);
            var command = setting switch
            {
                IpSetting.Address => ipv6 ? $"interface ipv6 delete address interface={id} address={key} store=persistent"
                    : $"interface ipv4 delete address name={id} address={key} store=persistent",
                IpSetting.Gateway => $"interface ipv{(ipv6 ? "6" : "4")} delete route prefix={(ipv6 ? "::/0" : "0.0.0.0/0")} interface={id} nexthop={key} store=persistent",
                _ => throw new ArgumentOutOfRangeException(nameof(setting)),
            };
            return new Ipv6PresetPlan(adapterId, index, new[] { ("Remove IP entry", command) }, null, ipv6);
        }

        internal static Ipv6PresetPlan PrepareDnsEdit(string adapterId, int index, IEnumerable<IPAddress> current,
            IPAddress address, IpEdit edit, bool ipv6 = true)
        {
            ValidateTarget(adapterId, index);
            ValidateDirectAddress(address, index, ipv6);
            var servers = current.GroupBy(WithoutScope).Select(group => group.First()).ToList();
            var key = WithoutScope(address);
            var position = servers.FindIndex(item => WithoutScope(item).Equals(key));
            if (edit == IpEdit.Add)
            {
                if (position >= 0)
                {
                    return EmptyPlan();
                }
                servers.Add(address);
            }
            else
            {
                if (position < 0)
                {
                    throw new InvalidOperationException("The selected DNS server is no longer on this adapter.");
                }
                if (edit == IpEdit.Remove)
                {
                    servers.RemoveAt(position);
                }
                else
                {
                    var next = edit == IpEdit.MoveUp ? position - 1 : position + 1;
                    if (next < 0 || next >= servers.Count)
                    {
                        return EmptyPlan();
                    }
                    (servers[position], servers[next]) = (servers[next], servers[position]);
                }
            }

            if (ipv6)
            {
                var settings = new TpfIpv6Settings { Included = true, Dns = servers.Select(item => item.ToString()).ToArray() };
                return Prepare(adapterId, index, settings, Array.Empty<TpfIpv6Entry>(), Array.Empty<TpfIpv6Entry>());
            }

            if (servers.Count == 0)
            {
                return new Ipv6PresetPlan(adapterId, index, new[]
                {
                    ("Clear IPv4 DNS servers", $"interface ipv4 set dnsservers name={index.ToString(CultureInfo.InvariantCulture)} source=static address=none"),
                }, null, ipv6: false);
            }

            foreach (var server in servers)
            {
                ValidateDirectAddress(server, index, ipv6: false);
            }
            return new Ipv6PresetPlan(adapterId, index, Array.Empty<(string, string)>(), string.Join(",", servers), ipv6: false);

            Ipv6PresetPlan EmptyPlan() => new Ipv6PresetPlan(adapterId, index, Array.Empty<(string, string)>(), null, ipv6);
        }

        internal static Ipv6PresetPlan PrepareIpv4Add(string adapterId, int index, IpSetting setting,
            IEnumerable<(IPAddress Address, int Value)> current, IPAddress address, int value)
        {
            ValidateTarget(adapterId, index);
            ValidateDirectAddress(address, index, ipv6: false);
            var maximum = setting == IpSetting.Address ? 32 : ushort.MaxValue;
            if (value < 0 || value > maximum)
            {
                throw new InvalidDataException("Enter a valid IPv4 prefix or gateway metric.");
            }

            var matching = current.Where(item => item.Address.Equals(address)).ToArray();
            if (matching.Length > 0)
            {
                if (!matching.Any(item => item.Value == value))
                {
                    throw new InvalidOperationException("The adapter already has this entry with a different prefix or metric.");
                }
                return new Ipv6PresetPlan(adapterId, index, Array.Empty<(string, string)>(), null, ipv6: false);
            }

            var id = index.ToString(CultureInfo.InvariantCulture);
            var amount = value.ToString(CultureInfo.InvariantCulture);
            var command = setting switch
            {
                IpSetting.Address => $"interface ipv4 add address name={id} address={address}/{amount} store=persistent",
                IpSetting.Gateway => $"interface ipv4 add route prefix=0.0.0.0/0 interface={id} nexthop={address} metric={amount} store=persistent",
                _ => throw new ArgumentOutOfRangeException(nameof(setting)),
            };
            return new Ipv6PresetPlan(adapterId, index, new[] { ("Add IPv4 entry", command) }, null, ipv6: false);
        }

        private static int GetInterfaceIndex(IPInterfaceProperties properties, bool ipv6) => ipv6
            ? GetIpv6Index(properties)
            : properties.GetIPv4Properties()?.Index ?? throw new InvalidOperationException("Windows has no IPv4 index for this adapter.");

        private static void ValidateDirectAddress(IPAddress address, int index, bool ipv6)
        {
            if (ipv6)
            {
                ValidateAddress(address, index, "entry");
            }
            else if (address.AddressFamily != AddressFamily.InterNetwork || address.Equals(IPAddress.Any)
                || address.Equals(IPAddress.Broadcast) || IPAddress.IsLoopback(address) || address.GetAddressBytes()[0] >= 224)
            {
                throw new InvalidDataException("Enter a usable unicast IPv4 address.");
            }
        }

        private static void ValidateTarget(string adapterId, int index)
        {
            if (index <= 0 || !Guid.TryParse(adapterId, out _))
            {
                throw new InvalidDataException("The selected adapter has no usable Windows IPv6 interface identifier.");
            }
        }
    }
}
