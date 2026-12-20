using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
public class DesktopAutomationTests : WinFormsTest
{
    private static AdapterObservation Connected() => new AdapterObservation
    {
        Id = "{20611699-2364-4227-9E24-0980138376ED}",
        Name = "Corporate Wi-Fi",
        Kind = AdapterKind.WiFi,
        Connected = true,
        Identity = new NetworkIdentity("My Café", "02-11-22-33-44-55")
    };

    [TestMethod]
    public void PrivateShortcutKeepsTheExactNetworkAndAdapterAndDoesNotReplaceFallbacks()
    {
        var adapter = Connected();
        var network = AutomationEditor.CurrentNetwork(adapter)!;
        var config = new AutomationConfig();
        config.Rules.Add(new AddressRule { Name = "private wi-fi", Match = NetworkMatch.Any, Policy = RulePolicy.Factory });
        var rule = PrivateNetworkRule.Add(config, adapter, network);
        Assert.AreEqual(RulePolicy.Stable, rule.Policy);
        Assert.AreEqual("Private Wi-Fi 2", rule.Name);
        Assert.AreEqual(adapter.Name, rule.AdapterLabel);
        Assert.AreEqual(Guid.Parse(adapter.Id), rule.Adapter.Id);
        Assert.AreEqual(MatchKind.Ssid, rule.Match.Kind);
        Assert.AreEqual("My Café", rule.Match.Value);
        var saved = AutomationConfig.FromJson(config.ToJson());
        Assert.AreEqual(2, saved.Rules.Count);
        Assert.AreEqual(RulePolicy.Factory, saved.Rules[0].Policy);
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(saved, adapter, network));
        saved.Rules[1].Enabled = false;
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(saved, adapter, network));
        Assert.IsFalse(saved.Rules[1].Enabled);
        Assert.AreEqual(2, saved.Rules.Count);
    }

    [TestMethod]
    public void PrivateShortcutHonorsEarlierSpecificRulesAndRefusesUnidentifiedNetworks()
    {
        var adapter = Connected();
        var config = new AutomationConfig();
        var network = AutomationEditor.CurrentNetwork(adapter)!;
        config.Rules.Add(new AddressRule { Name = "Home", Adapter = AdapterSpec.Parse("kind:wifi"), Match = network });
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(config, adapter, network));
        config.Rules.Clear();
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(config, adapter, NetworkMatch.Any));
        adapter.Connected = false;
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(config, adapter, network));
        adapter.Connected = true;
        adapter.Kind = AdapterKind.Virtual;
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(config, adapter, network));
        adapter.Kind = AdapterKind.Ethernet;
        adapter.Identity = new NetworkIdentity(null, "02-11-22-33-44-55");
        Assert.ThrowsException<AppException>(() => PrivateNetworkRule.Add(config, adapter, network));
        var wired = PrivateNetworkRule.Add(config, adapter, AutomationEditor.CurrentNetwork(adapter)!);
        Assert.AreEqual(MatchKind.GatewayMac, wired.Match.Kind);
        Assert.AreEqual("02-11-22-33-44-55", wired.Match.Value);
        Assert.AreEqual(1, config.Rules.Count);
    }

    [TestMethod]
    public void UnloadableTetheringMetadataPreservesWifiDirectFallback()
    {
        var missing = SupportInfo.NativeTetheringState(_ => throw new BadImageFormatException());
        Assert.IsNull(missing);
        var result = SupportInfo.DescribeHotspot(missing, () => true);
        Assert.AreEqual("unavailable", result.State);
        Assert.IsTrue(result.Warn);
        Assert.IsFalse(SupportInfo.DescribeHotspot(missing, () => false).Warn);
    }

    [DllImport("user32.dll")]
    private static extern int GetMenuItemID(IntPtr menu, int position);

    [TestMethod]
    public void TrayFindsNativeSubmenuCommandsAndHonorsDisabledParents()
    {
        using var tray = new ContextMenu();
        var pause = tray.MenuItems.Add("Pause automation");
        var leaf = pause.MenuItems.Add("For one hour");
        var exit = tray.MenuItems.Add("Exit");
        var exitId = GetMenuItemID(tray.Handle, exit.Index);
        var id = GetMenuItemID(pause.Handle, leaf.Index);
        Assert.IsTrue(id > 0);
        Assert.AreSame(leaf, NotificationArea.FindCommand(tray, id));
        Assert.AreSame(exit, NotificationArea.FindCommand(tray, exitId));
        pause.Enabled = false;
        Assert.IsNull(NotificationArea.FindCommand(tray, id));
        pause.Enabled = true;
        leaf.Enabled = false;
        Assert.IsNull(NotificationArea.FindCommand(tray, id));
    }
}
