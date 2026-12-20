using System.Net;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Core.Reporting;

namespace Dzmac.Tests;

[TestClass]
public class PresetPreviewTests
{
    private const string Original = "AC-11-22-33-44-55";

    private static PresetSnapshot Snapshot() => new PresetSnapshot
    {
        OriginalMac = Original, Ipv6Index = 7,
        Current = new NetworkReportEntry
        {
            ConfigId = "{3092FFC3-FAAA-4E2A-AF7D-3563EC8A2CC3}", ActiveMac = Original,
            Ipv4Addresses = new[] { new AdapterIpv4Address("192.0.2.20", "255.255.255.0") },
            Ipv4Gateways = new[] { ("192.0.2.1", (int?)5) },
            Ipv4DnsServers = new[] { "192.0.2.2" },
            Ipv6Addresses = new[] { new AdapterIpv6Address("2001:db8::1", 64) },
            Ipv6Gateways = new[] { ("fe80::1%7", (int?)1) },
            Ipv6DnsServers = new[] { "2001:db8::2" }
        },
        Proxy = new WindowsProxySettings.Snapshot(1, string.Empty)
    };

    private static TpfPreset Static() => new TpfPreset
    {
        MacMode = TpfMacMode.Excluded,
        Ipv4 = new TpfIpv4Settings
        {
            Enabled = true, IsStatic = true, Address = "192.0.2.20", SubnetMask = "255.255.255.0",
            GatewayEnabled = true, DefaultGateway = "192.0.2.1", GatewayMetric = 5,
            DnsEnabled = true, PrimaryDnsServer = "192.0.2.2"
        }
    };

    private static PresetPreview Preview(TpfPreset preset, PresetSnapshot? current = null)
        => PresetPreviewBuilder.Build(new PresetApplyPlan(preset, p => p.CustomMac, true, false, true), current ?? Snapshot());

    private static PresetPreviewRow Row(PresetPreview preview, string name) => preview.Rows.Single(r => r.Setting == name);

    [TestMethod]
    public void EmptyAndIdenticalPresetsSayNothingWillChange()
    {
        var empty = new TpfPreset { Ipv4 = new TpfIpv4Settings(), EditedProxy = new TpfProxySettings() };
        var plan = new PresetApplyPlan(empty, _ => throw new AssertFailedException("MAC excluded"), true, false, false);
        var preview = PresetPreviewBuilder.Build(plan, Snapshot());
        Assert.AreEqual(0, preview.Rows.Count);
        Assert.IsFalse(preview.HasChanges);
        Assert.AreEqual("Nothing will change.", preview.Summary);
        var same = Preview(Static());
        Assert.AreEqual(5, same.Rows.Count);
        Assert.IsFalse(same.HasChanges);
        Assert.IsTrue(same.Rows.All(r => r.Now == r.After));
        Assert.AreEqual(0, plan.CheckSeconds);
        Assert.ThrowsException<InvalidDataException>(() => NetworkPresetSettings.FromPreset(empty));
    }

    [TestMethod]
    public void OnlyFieldsThatDifferAreHighlighted()
    {
        var preset = Static();
        preset.Ipv4!.SubnetMask = "255.255.0.0";
        preset.Ipv4.PrimaryDnsServer = "192.0.2.5";
        var preview = Preview(preset);
        Assert.IsTrue(preview.HasChanges);
        CollectionAssert.AreEqual(new[] { "Subnet mask", "IPv4 DNS" }, preview.Rows.Where(r => r.Changed).Select(r => r.Setting).ToArray());
        Assert.AreEqual("255.255.255.0", Row(preview, "Subnet mask").Now);
        Assert.AreEqual("255.255.0.0", Row(preview, "Subnet mask").After);
        Assert.AreEqual("192.0.2.5", Row(preview, "IPv4 DNS").After);
        preset.Ipv4.DnsEnabled = preset.Ipv4.GatewayEnabled = false;
        Assert.AreEqual(3, Preview(preset).Rows.Count);
    }

    [TestMethod]
    public void DhcpToStaticShowsTheNewAddressAndGatewayMetric()
    {
        var current = Snapshot();
        current.Current.Dhcpv4Enabled = true;
        current.AutomaticDns4 = true;
        var preset = Static();
        preset.Ipv4!.Address = "192.0.2.25";
        preset.Ipv4.GatewayMetric = 15;
        var preview = Preview(preset, current);
        Assert.AreEqual("Automatic (DHCP)", Row(preview, "IPv4 mode").Now);
        Assert.AreEqual("Static", Row(preview, "IPv4 mode").After);
        Assert.AreEqual("192.0.2.25", Row(preview, "IPv4 address").After);
        Assert.AreEqual("192.0.2.1 (metric 15)", Row(preview, "IPv4 gateway").After);
        Assert.AreEqual("Automatic", Row(preview, "IPv4 DNS").Now);
        Assert.IsTrue(Row(preview, "IPv4 DNS").Changed);
        Assert.IsFalse(Row(preview, "Subnet mask").Changed);
    }

    [TestMethod]
    public void StaticToDhcpIgnoresStaleStaticEntriesAndResetsDnsUnlessExplicit()
    {
        var preset = Static();
        preset.Ipv4!.IsStatic = preset.Ipv4.DnsEnabled = false;
        var preview = Preview(preset);
        foreach (var name in new[] { "IPv4 mode", "IPv4 address", "Subnet mask", "IPv4 gateway" })
            Assert.AreEqual("Automatic (DHCP)", Row(preview, name).After, name);
        Assert.AreEqual("Automatic", Row(preview, "IPv4 DNS").After);
        var current = Snapshot();
        current.Current.Dhcpv4Enabled = current.AutomaticDns4 = true;
        Assert.IsFalse(Preview(preset, current).HasChanges);
        preset.Ipv4.DnsEnabled = true;
        Assert.AreEqual("192.0.2.2", Row(Preview(preset, current), "IPv4 DNS").After);
    }

    [TestMethod]
    public void NativeRecordsAndUnsavedEditsFollowTheApplyPrecedence()
    {
        var native = TpfDefaults.CreateDefaultFile().Presets.Single(p => p.Name == "Sample Network");
        Assert.IsNotNull(native.NativeRecord);
        Assert.AreEqual("192.168.1.2", Row(Preview(native), "IPv4 address").After);
        native.EditedNativeIpv4 = new TpfNativeIpv4Settings
        {
            Included = true, Addresses = new[] { ("192.0.2.31", "255.255.255.0"), ("192.0.2.32", "255.255.0.0") },
            Gateways = new[] { ("192.0.2.1", 0), ("192.0.2.2", 8) }, Dns = Array.Empty<string>()
        };
        var preview = Preview(native);
        Assert.AreEqual("192.0.2.31\r\n192.0.2.32", Row(preview, "IPv4 address").After);
        Assert.AreEqual("255.255.255.0\r\n255.255.0.0", Row(preview, "Subnet mask").After);
        Assert.AreEqual("192.0.2.1 (metric 1)\r\n192.0.2.2 (metric 8)", Row(preview, "IPv4 gateway").After);
        Assert.AreEqual("Automatic", Row(preview, "IPv4 DNS").After);
        native.EditedNativeIpv4.Addresses = Array.Empty<(string, string)>();
        native.EditedNativeIpv4.Gateways = null;
        Assert.AreEqual("IPv4 DNS", Preview(native).Rows.Single().Setting);
        native.EditedNativeIpv4.Included = false;
        Assert.IsFalse(Preview(native).HasChanges);
    }

    [TestMethod]
    public void RandomAddressIsDrawnOnceAndSharedWithTheApplyPlan()
    {
        foreach (var mode in new[] { TpfMacMode.Random, TpfMacMode.RandomWith02 })
        {
            var draws = 0;
            var plan = new PresetApplyPlan(new TpfPreset { MacMode = mode }, _ =>
            {
                draws++;
                return mode == TpfMacMode.Random ? "AC11223344FF" : "0211223344FF";
            }, true, false, true);
            var row = PresetPreviewBuilder.Build(plan, Snapshot()).Rows.Single();
            StringAssert.Contains(row.Setting, "Random");
            StringAssert.Contains(row.After, plan.Target!.ToString(MacAddress.MacDelimiter.Dash));
            Assert.AreEqual(row.After, PresetPreviewBuilder.Build(plan, Snapshot()).Rows.Single().After);
            Assert.AreEqual(1, draws);
            Assert.AreEqual("preset", plan.Options.Source);
            Assert.AreEqual("preset", plan.Options.Action);
            Assert.AreEqual(30, plan.CheckSeconds);
        }
    }

    [TestMethod]
    public void CustomAndOriginalCompareSavedAndLiveAddressesAndDescribeRestart()
    {
        var custom = new TpfPreset { MacMode = TpfMacMode.Custom, CustomMac = "00:11:22:33:44:FF" };
        var current = Snapshot();
        var row = Preview(custom, current).Rows.Single();
        Assert.AreEqual(Original, row.Now);
        Assert.AreEqual("00-11-22-33-44-FF (override)", row.After);
        var original = new TpfPreset { MacMode = TpfMacMode.Original };
        Assert.IsFalse(Preview(original, current).HasChanges);
        current.StoredMac = new MacAddress(custom.CustomMac);
        Assert.IsTrue(Preview(original, current).HasChanges);
        Assert.IsTrue(Preview(custom, current).HasChanges);
        var planned = new PresetApplyPlan(custom, p => p.CustomMac, false, true, false);
        var pending = PresetPreviewBuilder.Build(planned, current).Rows.Single();
        StringAssert.Contains(pending.Setting, "on restart");
        Assert.IsFalse(pending.Changed);
        current.Current.ActiveMac = "00-11-22-33-44-FF";
        Assert.IsFalse(Preview(custom, current).HasChanges);
        Assert.AreEqual(Original, Preview(original, current).Rows.Single().After);
    }

    [TestMethod]
    public void CompatiblePrefixesAreShownInDriverAttemptOrder()
    {
        var preset = new TpfPreset { MacMode = TpfMacMode.Custom, CustomMac = "0011223344FF" };
        var plan = new PresetApplyPlan(preset, p => p.CustomMac, true, true, true);
        var after = PresetPreviewBuilder.Build(plan, Snapshot()).Rows.Single().After;
        Assert.AreEqual("02-11-22-33-44-FF then 06-11-22-33-44-FF then 0A-11-22-33-44-FF then 0E-11-22-33-44-FF (override)", after);
    }

    [TestMethod]
    public void ManualIpv6KeepsOldEntriesAndAddsOnlyNewOnes()
    {
        var same = new TpfIpv6Entry(IPAddress.Parse("2001:db8::1"), 64);
        var extra = new TpfIpv6Entry(IPAddress.Parse("2001:db8::a"), 96);
        var ipv6 = new TpfIpv6Settings
        {
            Included = true, Addresses = new[] { same, extra, extra },
            Gateways = new[] { new TpfIpv6Entry(IPAddress.Parse("fe80::1"), 1), new TpfIpv6Entry(IPAddress.Parse("fe80::2"), 7) },
            Dns = new[] { "2001:DB8::2", "2001:db8::2", "2001:db8::3" }
        };
        var preset = new TpfPreset { EditedIpv6 = ipv6 };
        var preview = Preview(preset);
        Assert.AreEqual(3, preview.Rows.Count);
        Assert.AreEqual("2001:db8::1/64\r\n2001:db8::a/96", Row(preview, "IPv6 addresses").After);
        Assert.AreEqual("fe80::1 (metric 1)\r\nfe80::2 (metric 7)", Row(preview, "IPv6 gateway").After);
        Assert.AreEqual("2001:db8::2\r\n2001:db8::3", Row(preview, "IPv6 DNS").After);
        ipv6.Addresses = new[] { same };
        ipv6.Gateways = ipv6.Gateways.Take(1).ToArray();
        ipv6.Dns = new[] { "2001:DB8::2" };
        Assert.IsFalse(Preview(preset).HasChanges);
        ipv6.Addresses = new[] { new TpfIpv6Entry(same.Address, 80) };
        Assert.ThrowsException<InvalidOperationException>(() => Preview(preset));
    }

    [TestMethod]
    public void Ipv6DnsDistinguishesExcludedManualClearAndDhcp()
    {
        var ipv6 = new TpfIpv6Settings { Included = true, Dns = Array.Empty<string>() };
        var preset = new TpfPreset { EditedIpv6 = ipv6 };
        Assert.AreEqual("None", Preview(preset).Rows.Single().After);
        ipv6.UseDhcp = true;
        ipv6.Addresses = new[] { new TpfIpv6Entry(IPAddress.IPv6Loopback, 64) };
        var preview = Preview(preset);
        Assert.AreEqual(2, preview.Rows.Count);
        Assert.AreEqual("Automatic", Row(preview, "IPv6 DNS").After);
        Assert.AreEqual("Automatic (DHCP)", Row(preview, "IPv6 mode").After);
        var current = Snapshot();
        current.AutomaticDns6 = current.Current.Dhcpv6Enabled = true;
        Assert.IsFalse(Preview(preset, current).HasChanges);
        ipv6.Dns = null;
        Assert.AreEqual("IPv6 mode", Preview(preset).Rows.Single().Setting);
        ipv6.Included = false;
        Assert.AreEqual(0, Preview(preset).Rows.Count);
    }

    [TestMethod]
    public void ProxyUsesTheSameEndpointAndEnableFlagAsWindows()
    {
        var proxy = new TpfProxySettings { Included = true, Enabled = true, Server = "2001:db8::10", Port = 3128 };
        var preset = new TpfPreset { EditedProxy = proxy };
        var row = Preview(preset).Rows.Single();
        Assert.AreEqual("Windows proxy", row.Setting);
        Assert.AreEqual("Off", row.Now);
        Assert.AreEqual("[2001:db8::10]:3128", row.After);
        var current = Snapshot();
        current.Proxy = new WindowsProxySettings.Snapshot(3, row.After);
        Assert.IsFalse(Preview(preset, current).HasChanges);
        proxy.Enabled = false;
        Assert.AreEqual("Off", Preview(preset, current).Rows.Single().After);
        current.Proxy = new WindowsProxySettings.Snapshot(1, "old.example:80");
        Assert.IsFalse(Preview(preset, current).HasChanges);
        current.Proxy = null;
        Assert.ThrowsException<InvalidOperationException>(() => Preview(preset, current));
    }

    [TestMethod]
    public void PresetDeclineOrRepeatedRefusalStopsBeforeNetworkSettings()
    {
        var preset = Static();
        preset.MacMode = TpfMacMode.Custom;
        var plan = new PresetApplyPlan(preset, _ => Original, true, false, true);
        var refusal = new MacOperationResult
        {
            Code = MacResultCodes.NotApplied, Requested = plan.Target, RefusalKind = AdapterKind.WiFi
        };
        int offers = 0, writes = 0;
        var cancelled = plan.Execute(() => refusal, _ => { offers++; return null; }, () => writes++);
        Assert.IsFalse(cancelled.Applied);
        Assert.AreEqual(1, offers);
        Assert.ThrowsException<AppException>(() =>
            plan.Execute(() => refusal, _ => { offers++; return refusal; }, () => writes++));
        Assert.AreEqual(2, offers);
        Assert.AreEqual(0, writes);
        refusal.Code = MacResultCodes.AccessDenied;
        Assert.ThrowsException<AppException>(() =>
            plan.Execute(() => refusal, _ => throw new AssertFailedException(), () => writes++));
        Assert.AreEqual(0, writes);
    }

    [TestMethod]
    public void AcceptedPresetRetryUsesDisplayedAddressBeforeNetworkSettings()
    {
        var preset = Static();
        preset.MacMode = TpfMacMode.Custom;
        var plan = new PresetApplyPlan(preset, _ => Original, true, true, true);
        var order = new List<string>();
        var completed = plan.Execute(() =>
        {
            order.Add("first");
            return new MacOperationResult
            {
                Code = MacResultCodes.HardwareLocked, Requested = plan.Target, RefusalKind = AdapterKind.WiFi
            };
        }, retry =>
        {
            order.Add(retry.Target.ToString());
            return new MacOperationResult { Success = true, Note = "Applied" };
        }, () => order.Add("network"));
        Assert.IsTrue(completed.Applied);
        Assert.AreEqual("Applied", completed.Note);
        CollectionAssert.AreEqual(new[] { "first", "021122334455", "network" }, order);
    }

    [TestMethod]
    public void NetworkOnlyPresetsSkipMacAndRestorePreservesWarnings()
    {
        var preset = Static();
        var plan = new PresetApplyPlan(preset, _ => throw new AssertFailedException(), true, false, true);
        var writes = 0;
        Assert.IsTrue(plan.Execute(() => throw new AssertFailedException(), _ => throw new AssertFailedException(),
            () => writes++).Applied);
        preset.MacMode = TpfMacMode.Original;
        var original = new PresetApplyPlan(preset, _ => string.Empty, true, false, true);
        var result = original.Execute(() => new MacOperationResult { Code = MacResultCodes.StillChanged, Message = "Still changed" },
            _ => throw new AssertFailedException(), () => writes++);
        Assert.AreEqual("Still changed", result.Note);
        Assert.AreEqual(2, writes);
    }

    [TestMethod]
    public void InvalidNetworkSettingsAreReportedBeforeAnyMacChange()
    {
        var bad = Static();
        bad.MacMode = TpfMacMode.Original;
        bad.Ipv4!.Address = "invalid";
        Assert.ThrowsException<InvalidDataException>(() => Preview(bad));
        bad.Ipv4.Enabled = false;
        bad.EditedProxy = new TpfProxySettings { Included = true, Enabled = true, Port = -1 };
        Assert.ThrowsException<InvalidDataException>(() => Preview(bad));
    }
}
