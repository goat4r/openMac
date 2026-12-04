using System.Net;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Tests;

[TestClass]
public class Ipv6PresetPlanTests
{
    private const string Adapter = "{00000000-0000-0000-0000-000000000123}";

    [TestMethod]
    public void Prepare_AddsMissingStaticEntriesAndRetainsDnsOrder()
    {
        var settings = new TpfIpv6Settings
        {
            Included = true,
            Addresses = new[] { Entry("2001:db8::10", 64), Entry("2001:db8::11", 96), Entry("2001:db8::11", 96) },
            Gateways = new[] { Entry("fe80::1%7", 10), Entry("fe80::2", 20) },
            Dns = new[] { "2001:db8::54", "2001:db8::53", "2001:0db8::54" },
        };

        var plan = Ipv6PresetPlan.Prepare(Adapter, 7, settings,
            new[] { Entry("2001:db8::10", 64) }, new[] { Entry("fe80::2%7", 20) });
        Assert.AreEqual(3, plan.Count);
        Assert.AreEqual("2001:db8::54,2001:db8::53", plan.DnsServers);
        CollectionAssert.AreEqual(new[]
        {
            "interface ipv6 add address interface=7 address=2001:db8::11/96 store=persistent",
            "interface ipv6 add route prefix=::/0 interface=7 nexthop=fe80::1 metric=10 store=persistent",
        }, plan.Commands.Select(step => step.Arguments).ToArray());

        settings.Dns = null;
        var repeat = Ipv6PresetPlan.Prepare(Adapter, 7, settings, settings.Addresses, settings.Gateways);
        Assert.AreEqual(0, repeat.Count);
    }

    [TestMethod]
    public void Prepare_DhcpSelectsAutomaticModeAndIgnoresDormantStaticEntries()
    {
        var settings = new TpfIpv6Settings
        {
            Included = true,
            UseDhcp = true,
            Addresses = new[] { Entry("2001:db8::10", 64) },
            Gateways = new[] { Entry("fe80::1", 3) },
            Dns = Array.Empty<string>(),
        };
        var plan = Ipv6PresetPlan.Prepare(Adapter, 7, settings, Array.Empty<TpfIpv6Entry>(), Array.Empty<TpfIpv6Entry>());
        Assert.AreEqual(3, plan.Count);
        CollectionAssert.AreEqual(new[]
        {
            "interface ipv6 set interface interface=7 routerdiscovery=enabled managedaddress=enabled otherstateful=enabled store=persistent",
            "interface ipv6 set interface interface=7 routerdiscovery=enabled store=active",
            "interface ipv6 set dnsservers name=7 source=dhcp",
        }, plan.Commands.Select(step => step.Arguments).ToArray());

        settings.Included = false;
        Assert.AreEqual(0, Ipv6PresetPlan.Prepare(Adapter, 7, settings, Array.Empty<TpfIpv6Entry>(), Array.Empty<TpfIpv6Entry>()).Count);
    }

    [TestMethod]
    public void Prepare_ChecksConflictsAndAllDnsBeforeReturningAnyPlan()
    {
        var settings = new TpfIpv6Settings { Included = true, Addresses = new[] { Entry("2001:db8::10", 64) } };
        Assert.ThrowsException<InvalidOperationException>(() => Ipv6PresetPlan.Prepare(Adapter, 7, settings,
            new[] { Entry("2001:db8::10", 96) }, Array.Empty<TpfIpv6Entry>()));

        settings.Dns = new[] { "fe80::1%8" };
        Assert.ThrowsException<InvalidDataException>(() => Ipv6PresetPlan.Prepare(Adapter, 7, settings,
            Array.Empty<TpfIpv6Entry>(), Array.Empty<TpfIpv6Entry>()));
    }

    [TestMethod]
    public void DhcpLeaseArguments_RequiresAnExactNamedAdapter()
    {
        Assert.AreEqual("/renew6 \"Local Ethernet\"", Ipv6PresetPlan.MakeDhcpLeaseArguments("Local Ethernet", renew: true));
        Assert.AreEqual("/release6 \"Local Ethernet\"", Ipv6PresetPlan.MakeDhcpLeaseArguments("Local Ethernet", renew: false));
        Assert.ThrowsException<InvalidOperationException>(() => Ipv6PresetPlan.MakeDhcpLeaseArguments("*", renew: false));
        Assert.ThrowsException<InvalidOperationException>(() => Ipv6PresetPlan.MakeDhcpLeaseArguments("", renew: true));
        Assert.ThrowsException<InvalidOperationException>(() => Ipv6PresetPlan.MakeDhcpLeaseArguments("\" Ethernet", renew: true));
    }

    [TestMethod]
    public void PrepareDnsEdit_PreservesOrderAndMatchesScopedRows()
    {
        var first = IPAddress.Parse("fe80::1%7");
        var second = IPAddress.Parse("2001:db8::53");
        var current = new[] { first, second };
        var move = Ipv6PresetPlan.PrepareDnsEdit(Adapter, 7, current, IPAddress.Parse("fe80::1"), IpEdit.MoveDown);
        Assert.AreEqual("2001:db8::53,fe80::1%7", move.DnsServers);
        Assert.AreEqual(0, Ipv6PresetPlan.PrepareDnsEdit(Adapter, 7, current, first, IpEdit.MoveUp).Count);
        Assert.AreEqual(0, Ipv6PresetPlan.PrepareDnsEdit(Adapter, 7, current, first, IpEdit.Add).Count);
        Assert.ThrowsException<InvalidOperationException>(() =>
            Ipv6PresetPlan.PrepareDnsEdit(Adapter, 7, current, IPAddress.Parse("2001:db8::54"), IpEdit.Remove));
    }

    [TestMethod]
    public void PrepareDnsEdit_RemovingLastEntryClearsOnlyIpv6Dns()
    {
        var server = IPAddress.Parse("2001:db8::53");
        var plan = Ipv6PresetPlan.PrepareDnsEdit(Adapter, 7, new[] { server }, server, IpEdit.Remove);
        Assert.AreEqual("interface ipv6 set dnsservers name=7 source=static address=none", plan.Commands.Single().Arguments);
        Assert.IsNull(plan.DnsServers);
    }

    [TestMethod]
    public void PrepareRemoval_RequiresAManualEntryAndUsesOneInterface()
    {
        var gateway = IPAddress.Parse("fe80::1%7");
        var plan = Ipv6PresetPlan.PrepareRemoval(Adapter, 7, IpSetting.Gateway, new[] { gateway }, IPAddress.Parse("fe80::1"));
        Assert.AreEqual("interface ipv6 delete route prefix=::/0 interface=7 nexthop=fe80::1 store=persistent", plan.Commands.Single().Arguments);
        Assert.ThrowsException<InvalidOperationException>(() =>
            Ipv6PresetPlan.PrepareRemoval(Adapter, 7, IpSetting.Address, Array.Empty<IPAddress>(), IPAddress.Parse("2001:db8::10")));
    }

    [TestMethod]
    public void PrepareIpv4Add_UsesTheIpv4InterfaceAndValidatesThePrefix()
    {
        var address = IPAddress.Parse("192.0.2.10");
        var plan = Ipv6PresetPlan.PrepareIpv4Add(Adapter, 5, IpSetting.Address, Array.Empty<(IPAddress, int)>(), address, 24);
        Assert.AreEqual("interface ipv4 add address name=5 address=192.0.2.10/24 store=persistent", plan.Commands.Single().Arguments);
        Assert.AreEqual(0, Ipv6PresetPlan.PrepareIpv4Add(Adapter, 5, IpSetting.Address, new[] { (address, 24) }, address, 24).Count);
        Assert.ThrowsException<InvalidDataException>(() =>
            Ipv6PresetPlan.PrepareIpv4Add(Adapter, 5, IpSetting.Address, Array.Empty<(IPAddress, int)>(), address, 33));
    }

    [TestMethod]
    public void PrepareIpv4DnsEdit_PreservesOrderAndCanClearTheLastServer()
    {
        var first = IPAddress.Parse("192.0.2.53");
        var second = IPAddress.Parse("192.0.2.54");
        var move = Ipv6PresetPlan.PrepareDnsEdit(Adapter, 5, new[] { first, second }, second, IpEdit.MoveUp, ipv6: false);
        Assert.AreEqual("192.0.2.54,192.0.2.53", move.DnsServers);
        var clear = Ipv6PresetPlan.PrepareDnsEdit(Adapter, 5, new[] { first }, first, IpEdit.Remove, ipv6: false);
        Assert.AreEqual("interface ipv4 set dnsservers name=5 source=static address=none", clear.Commands.Single().Arguments);
    }

    private static TpfIpv6Entry Entry(string address, int value) => new TpfIpv6Entry(IPAddress.Parse(address), value);
}
