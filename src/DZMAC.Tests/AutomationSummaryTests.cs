using System.Net;
using System.Net.NetworkInformation;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class AutomationSummaryTests
{
    private static readonly DateTime Noon = new DateTime(2026, 3, 19, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
    private readonly AutomationConfig _config = new AutomationConfig();
    private readonly AgentStateFile _state = new AgentStateFile();
    private readonly AdapterObservation _wifi = new AdapterObservation
    {
        Id = "{11111111-1111-1111-1111-111111111111}", Kind = AdapterKind.WiFi,
        Connected = true, Identity = new NetworkIdentity("Home", null), Live = new MacAddress("021122334455")
    };

    private AutomationSummary Summary(PauseMode mode = PauseMode.None)
        => new AutomationSummary(_config, _state, new PauseStatus(mode), Noon);

    private ScheduleEntry Schedule(string trigger = "every:6h")
    {
        var entry = new ScheduleEntry { Name = "Daily", On = ScheduleTrigger.Parse(trigger), CreatedUtc = Noon };
        _config.Schedules.Add(entry);
        return entry;
    }

    [TestMethod]
    public void SpecificRuleBeatsFallbackAndDoesNotNeedAMachineKey()
    {
        _config.Rules.Add(new AddressRule { Name = "Default", Policy = RulePolicy.Random });
        _config.Rules.Add(new AddressRule { Name = "Home Net", Match = new NetworkMatch(MatchKind.Ssid, "Home") });
        Assert.IsTrue(Summary().NeedsSsid);
        Assert.IsFalse(Summary().NeedsGateway);
        Assert.AreEqual("Home Net · stable", Summary().Describe(_wifi, null).Text);
        _wifi.Connected = false;
        var fallback = Summary().Describe(_wifi, null);
        Assert.AreEqual("new address each connection", fallback.Text);
        StringAssert.Contains(fallback.Tip, "Default");
        _config.Rules[0].Policy = RulePolicy.Factory;
        Assert.AreEqual("Default · factory", Summary().Describe(_wifi, null).Text);
        _config.Rules[0].Policy = RulePolicy.Fixed;
        _config.Rules[0].FixedAddress = _wifi.Live;
        Assert.AreEqual("Default · fixed", Summary().Describe(_wifi, null).Text);
    }

    [TestMethod]
    public void IntervalUsesCreationThenLastRunThenDueNowWithoutChangingState()
    {
        Schedule();
        Assert.AreEqual("every 6 h · next 18:00", Summary().Describe(_wifi, null).Text);
        Assert.AreEqual(0, _state.ScheduleLastRunUtc.Count);
        _state.ScheduleLastRunUtc["DAILY"] = Noon.AddHours(-3);
        Assert.AreEqual("every 6 h · next 15:00", Summary().Describe(_wifi, null).Text);
        _state.ScheduleLastRunUtc["Daily"] = Noon.AddHours(-6);
        Assert.AreEqual("every 6 h · due now", Summary().Describe(_wifi, null).Text);
        Assert.AreEqual(Noon.AddHours(-6), _state.ScheduleLastRunUtc["Daily"]);
    }

    [TestMethod]
    public void EventAndLongSchedulesShowLocalTriggersAndPreserveAllNames()
    {
        Schedule("boot").Name = "Boot";
        Schedule("logon").Name = "Session";
        Schedule("every:90m").Name = "Short";
        Schedule("every:2d");
        var cell = Summary().Describe(_wifi, null);
        StringAssert.Contains(cell.Text, "at startup");
        StringAssert.Contains(cell.Text, "at sign-in");
        StringAssert.StartsWith(cell.Text, "every 90 min · next 13:30");
        Assert.IsFalse(Summary().NeedsSsid);
        StringAssert.Contains(cell.Text, "every 2 d · next " + Noon.AddDays(2).ToLocalTime().ToString("MMM d HH:mm"));
        foreach (var schedule in _config.Schedules) StringAssert.Contains(cell.Tip, schedule.Name);
    }

    [TestMethod]
    public void BothShowTheScheduleButExplainAgentPrecedenceEvenOffNetwork()
    {
        Schedule();
        _config.Rules.Add(new AddressRule { Name = "Home", Match = new NetworkMatch(MatchKind.Ssid, "Home") });
        var cell = Summary().Describe(_wifi, null);
        Assert.AreEqual("Home · stable | every 6 h · skipped", cell.Text);
        StringAssert.Contains(cell.Tip, "enabled rule");
        _wifi.Identity = NetworkIdentity.None;
        Assert.AreEqual("every 6 h · skipped", Summary().Describe(_wifi, null).Text);
    }

    [TestMethod]
    public void PausedSkipsNextTimeAndDoesNotLabelUnrelatedOrDisabledEntries()
    {
        Assert.AreEqual("", Summary().Describe(_wifi, null).Text);
        var schedule = Schedule();
        var paused = Summary(PauseMode.UntilResumed);
        var cell = paused.Describe(_wifi, null);
        Assert.AreEqual("Paused | every 6 h", cell.Text);
        StringAssert.Contains(cell.Tip, "until resumed");
        schedule.Enabled = false;
        _config.Rules.Add(new AddressRule { Name = "Off", Enabled = false });
        _config.Rules.Add(new AddressRule { Name = "Cable", Adapter = AdapterSpec.Parse("kind:ethernet") });
        Assert.AreEqual("", Summary(PauseMode.UntilRestart).Describe(_wifi, null).Text);
        _config.Rules[0].Enabled = true;
        Assert.AreEqual("Paused | Off · stable", Summary(PauseMode.UntilRestart).Describe(_wifi, null).Text);
    }

    [TestMethod]
    public void OnlyAnObservedMismatchGetsTheMarkAndBothAddressesInTheTip()
    {
        Schedule("logon");
        var summary = Summary();
        var configured = new MacAddress("02AABBCCDDEE");
        var mismatch = summary.Describe(_wifi, configured);
        Assert.AreEqual("! at sign-in", mismatch.Text);
        StringAssert.Contains(mismatch.Tip, "02-AA-BB-CC-DD-EE");
        StringAssert.Contains(mismatch.Tip, "02-11-22-33-44-55");
        Assert.AreEqual("at sign-in", summary.Describe(_wifi, _wifi.Live).Text);
        Assert.AreEqual("at sign-in", summary.Describe(_wifi, null).Text);
        _wifi.Live = null;
        Assert.AreEqual("at sign-in", summary.Describe(_wifi, configured).Text);
        _wifi.Live = NetworkAdapter.UnknownMacAddress;
        Assert.AreEqual("at sign-in", summary.Describe(_wifi, configured).Text);
    }

    [TestMethod]
    public void FileLookupIsReadOnlyAndHidesColumnWhenEmptyOrDamaged()
    {
        var previous = AutomationStore.Folder;
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            AutomationStore.Folder = folder;
            Assert.IsNull(AutomationSummary.Read());
            Assert.IsFalse(Directory.Exists(folder));
            Directory.CreateDirectory(folder);
            File.WriteAllText(AutomationStore.ConfigPath, _config.ToJson());
            Assert.IsNull(AutomationSummary.Read());
            _config.Rules.Add(new AddressRule { Name = "Stable" });
            File.WriteAllText(AutomationStore.ConfigPath, _config.ToJson());
            Assert.AreEqual("Stable · stable", AutomationSummary.Read()!.Describe(_wifi, null).Text);
            _config.Rules.Clear();
            Schedule().Enabled = false;
            File.WriteAllText(AutomationStore.ConfigPath, _config.ToJson());
            Assert.AreEqual("", AutomationSummary.Read()!.Describe(_wifi, null).Text);
            File.WriteAllText(AutomationStore.ConfigPath, "{bad");
            Assert.IsNull(AutomationSummary.Read());
            Assert.AreEqual("{bad", File.ReadAllText(AutomationStore.ConfigPath));
            CollectionAssert.AreEqual(new[] { AutomationStore.ConfigPath }, Directory.GetFiles(folder));
        }
        finally
        {
            AutomationStore.Folder = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void PassiveGatewayMatchRequiresInterfaceAddressAndValidCachedEntry()
    {
        var ip = IPAddress.Parse("192.0.2.1");
        var table = new byte[28];
        table[0] = 1;
        table[4] = 17;
        table[8] = 6;
        new byte[] { 2, 1, 2, 3, 4, 5 }.CopyTo(table, 12);
        ip.GetAddressBytes().CopyTo(table, 20);
        table[24] = 3;
        var gateway = AdapterSnapshot.FindGateway(table, 17, ip);
        Assert.AreEqual("02-01-02-03-04-05", gateway);
        Assert.IsNull(AdapterSnapshot.FindGateway(table, 18, ip));
        Assert.IsNull(AdapterSnapshot.FindGateway(table, 17, IPAddress.Parse("192.0.2.2")));
        table[24] = 2;
        Assert.IsNull(AdapterSnapshot.FindGateway(table, 17, ip));
        Assert.IsNull(AdapterSnapshot.FindGateway(table.Take(24).ToArray(), 17, ip));
        _config.Rules.Add(new AddressRule { Name = "Router", Match = new NetworkMatch(MatchKind.GatewayMac, gateway!) });
        Assert.IsTrue(Summary().NeedsGateway);
        _wifi.Identity = new NetworkIdentity(null, gateway);
        Assert.AreEqual("Router · stable", Summary().Describe(_wifi, null).Text);
    }

    [TestMethod]
    public void DisconnectedSnapshotUsesTheSameAdapterKindWithoutNetworkIdentity()
    {
        var snapshot = AdapterSnapshot.Observe(new OfflineAdapter(), _wifi.Live, true, true);
        Assert.IsFalse(snapshot.Connected);
        Assert.IsNull(snapshot.Identity.Primary);
        Assert.AreEqual(_wifi.Live, snapshot.Live);
        Assert.AreEqual(AdapterKind.Ethernet, snapshot.Kind);
    }

    private sealed class OfflineAdapter : NetworkInterface
    {
        public override string Id => "{22222222-2222-2222-2222-222222222222}";
        public override string Description => "Offline";
        public override OperationalStatus OperationalStatus => OperationalStatus.Down;
        public override NetworkInterfaceType NetworkInterfaceType => NetworkInterfaceType.Ethernet;
    }
}
