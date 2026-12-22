using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
public class AutomationEditorTests : WinFormsTest
{
    private static readonly DateTime Now = new DateTime(2026, 12, 18, 15, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void CurrentNetworkPrefersTheExactWifiNameThenTheRouter()
    {
        var adapter = new AdapterObservation { Connected = true, Identity = new NetworkIdentity("Cafe & Bar ", "00:11:22:33:44:55") };
        var match = AutomationEditor.CurrentNetwork(adapter)!;
        Assert.AreEqual(MatchKind.Ssid, match.Kind);
        Assert.AreEqual("Cafe & Bar ", match.Value);
        adapter.Identity = new NetworkIdentity(null, "00:11:22:33:44:55");
        match = AutomationEditor.CurrentNetwork(adapter)!;
        Assert.AreEqual(MatchKind.GatewayMac, match.Kind);
        Assert.AreEqual("00-11-22-33-44-55", match.Value);
        adapter.Connected = false;
        Assert.IsNull(AutomationEditor.CurrentNetwork(adapter));
        Assert.IsNull(AutomationEditor.CurrentNetwork(null));
        Assert.IsNull(AutomationEditor.CurrentNetwork(new AdapterObservation { Connected = true }));
    }

    [TestMethod]
    public void BrandLabelsKeepTheManufacturersCapitalizationAndStoredKeys()
    {
        foreach (var label in new[] { "Apple", "Samsung", "Intel", "Dell", "HP", "Lenovo", "Microsoft", "Google",
            "Xiaomi", "Huawei", "Sony", "Realtek", "TP-Link", "ASUS", "Nintendo" })
        {
            var key = "brand:" + label.ToLowerInvariant();
            Assert.IsTrue(DesktopPreferences.RandomStyles.Contains(key), key);
            Assert.AreEqual("Brand - " + label, AutomationEditor.Style(key));
        }
        Assert.AreEqual("Brand - TP-Link (02)", AutomationEditor.Style("brand:Tp-Link", true));
    }

    [TestMethod]
    public void EditorValidatesFixedAddresses()
    {
        Assert.AreEqual("0211223344FF", AutomationEditor.Address("02:11:22:33:44:ff").ToString());
        foreach (var invalid in new[] { "03-11-22-33-44-55", "000000000000", "123", "02-11-33-GG-00-AA" })
            Assert.ThrowsException<FormatException>(() => AutomationEditor.Address(invalid));
    }

    [TestMethod]
    public void EditingAnExistingRulePreservesOrderingAndRejectsDuplicateNetworks()
    {
        var config = new AutomationConfig();
        AddressRule Rule(string name, string network) => new AddressRule
        {
            Name = name, Adapter = AdapterSpec.Parse("kind:wifi"),
            Match = new NetworkMatch(MatchKind.Ssid, network)
        };
        AutomationEditor.SaveRule(config, -1, Rule("First", "Home"));
        AutomationEditor.SaveRule(config, -1, Rule("Second", "HOME"));
        AutomationEditor.SaveRule(config, 0, Rule("Changed", "Home"));
        CollectionAssert.AreEqual(new[] { "Changed", "Second" }, config.Rules.Select(r => r.Name).ToArray());
        Assert.ThrowsException<FormatException>(() => AutomationEditor.SaveRule(config, 0, Rule("Third", "HOME")));
        Assert.AreEqual("Changed", config.Rules[0].Name);
    }

    [TestMethod]
    public void ConflictCheckRejectsConcurrentRuleAndScheduleEdits()
    {
        var config = new AutomationConfig();
        config.Rules.Add(new AddressRule { Name = "Home" });
        AutomationEditor.SaveSchedule(config, -1, new ScheduleEntry { Name = "Weekly" });
        var copy = AutomationConfig.FromJson(config.ToJson());
        AutomationEditor.RequireCurrent(config, copy);
        copy.Rules[0].Enabled = false;
        Assert.ThrowsException<InvalidOperationException>(() => AutomationEditor.RequireCurrent(config, copy));
        copy.Rules[0].Enabled = true;
        copy.Schedules.Clear();
        Assert.ThrowsException<InvalidOperationException>(() => AutomationEditor.RequireCurrent(config, copy));
    }

    [TestMethod]
    public void NextDueFollowsSchedulerCreationAndLastPassTimes()
    {
        var schedule = new ScheduleEntry { Name = "Repeat", CreatedUtc = Now, On = ScheduleTrigger.Parse("every:90m") };
        Assert.AreEqual("Every 90 minutes", AutomationEditor.Frequency(schedule.On));
        Assert.AreEqual(AutomationEditor.Time(Now.AddMinutes(90)), AutomationEditor.Next(schedule, null, Now));
        Assert.AreEqual("Due", AutomationEditor.Next(schedule, null, Now.AddMinutes(90)));
        Assert.AreEqual(AutomationEditor.Time(Now.AddHours(2)), AutomationEditor.Next(schedule, Now.AddMinutes(30), Now.AddHours(1)));
        schedule.On = ScheduleTrigger.Parse("boot");
        Assert.AreEqual("At startup", AutomationEditor.Next(schedule, null, Now));
        schedule.On = ScheduleTrigger.Parse("logon");
        Assert.AreEqual("At sign-in", AutomationEditor.Next(schedule, null, Now));
        schedule.Enabled = false;
        Assert.AreEqual("Off", AutomationEditor.Next(schedule, null, Now));
    }

    [STATestMethod]
    public void AutomationHistoryFollowsSelectionAcrossClears()
    {
        using var dialog = new AutomationDialog(null, showAgent: true);
        var tabs = dialog.Controls.OfType<TabControl>().Single();
        var page = tabs.TabPages.Cast<TabPage>().Single(p => p.Text == "Agent");
        var history = page.Controls.OfType<ListView>().Single();
        var detail = page.Controls.OfType<TextBox>().Single();
        _ = history.Handle;
        _ = dialog.Handle;
        foreach (var message in new[] { "First", "Second" })
        {
            history.Items.Clear();
            history.Items.Add(new ListViewItem("Entry") { Tag = message }).Selected = true;
            Assert.AreEqual(message, detail.Text);
        }
    }

    [STATestMethod]
    public void RuleEditorToleratesLosingAndRestoringTheAdapterSelection()
    {
        using var dialog = new AutomationEntryDialog(new AutomationConfig(), false, -1, Array.Empty<AdapterObservation>(), null);
        var adapter = dialog.Controls.OfType<ComboBox>().Single();
        _ = adapter.Handle;
        var selected = adapter.SelectedIndex;
        adapter.SelectedIndex = -1;
        adapter.SelectedIndex = selected;
        Assert.IsNotNull(adapter.SelectedItem);
    }

    [STATestMethod]
    public void EditorsKeepOfflineAdaptersAndHaveSeparateRadioGroups()
    {
        var config = new AutomationConfig();
        var adapter = AdapterSpec.Parse("{CD63E89F-179E-4FD9-A975-5F92E08FDB01}");
        config.Rules.Add(new AddressRule
        {
            Name = "Offline", Adapter = adapter, AdapterLabel = "USB network",
            Match = new NetworkMatch(MatchKind.Ssid, "Lab"),
            Policy = RulePolicy.Random, Mode = "brand:intel"
        });
        using var dialog = new AutomationEntryDialog(config, false, 0, Array.Empty<AdapterObservation>(), null);
        Assert.AreEqual("USB network", dialog.Controls.OfType<ComboBox>().Single().SelectedItem);
        var groups = dialog.Controls.OfType<GroupBox>().ToArray();
        Assert.AreEqual(2, groups.Length);
        Assert.IsTrue(groups.All(g => g.Controls.OfType<RadioButton>().Count(r => r.Checked) == 1));
        Assert.IsTrue(groups[1].Controls.OfType<ComboBox>().Single().Enabled);
        Assert.AreEqual("Lab", groups[0].Controls.OfType<TextBox>().Single(t => t.Enabled).Text);
        Assert.IsNull(dialog.Rule);
    }

    [STATestMethod]
    public void ScheduleEditorShowsStoredIntervalWithoutWritingChanges()
    {
        var config = new AutomationConfig();
        config.Schedules.Add(new ScheduleEntry { Name = "Weekend", On = ScheduleTrigger.Parse("every:2d") });
        var before = config.ToJson();
        using var dialog = new AutomationEntryDialog(config, true, 0, Array.Empty<AdapterObservation>(), null);
        var group = dialog.Controls.OfType<GroupBox>().First();
        var amount = group.Controls.OfType<NumericUpDown>().Single();
        Assert.AreEqual(2m, amount.Value);
        Assert.AreEqual("days", group.Controls.OfType<ComboBox>().Single().SelectedItem);
        amount.Value = 3;
        Assert.AreEqual(before, config.ToJson());
        Assert.IsNull(dialog.Schedule);
    }
}
