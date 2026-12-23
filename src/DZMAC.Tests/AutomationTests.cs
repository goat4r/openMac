using System.Xml;
using Dzmac.Cli.Commands;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class AutomationTests
{
    private const string WifiId = "{11111111-1111-1111-1111-111111111111}";
    private const string EthId = "{22222222-2222-2222-2222-222222222222}";
    private static readonly byte[] Secret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly DateTime T0 = new DateTime(2026, 12, 17, 8, 0, 0, DateTimeKind.Utc);

    private static MacAddress Mac(string hex) => new MacAddress(hex);

    private static AdapterObservation Wifi(string? ssid, string live = "525400AABB01", bool connected = true) => new AdapterObservation
    {
        Id = WifiId,
        Name = "Wi-Fi",
        Description = "Test Wireless Adapter",
        Kind = AdapterKind.WiFi,
        Connected = connected,
        Identity = connected ? new NetworkIdentity(ssid, null) : NetworkIdentity.None,
        Live = Mac(live),
        Factory = Mac("525400AABB01"),
    };

    private static AdapterObservation Ethernet(string? gateway, string live = "525400CCDD01", bool connected = true) => new AdapterObservation
    {
        Id = EthId,
        Name = "Ethernet",
        Description = "Test Ethernet Adapter",
        Kind = AdapterKind.Ethernet,
        Connected = connected,
        Identity = connected ? new NetworkIdentity(null, gateway) : NetworkIdentity.None,
        Live = Mac(live),
        Factory = Mac("525400CCDD01"),
    };

    private static AddressRule Rule(string name, string adapter, RulePolicy policy, NetworkMatch? match = null, string? mac = null) => new AddressRule
    {
        Name = name,
        Adapter = AdapterSpec.Parse(adapter),
        Match = match ?? NetworkMatch.Any,
        Policy = policy,
        FixedAddress = mac is null ? null : Mac(mac),
    };

    // ------------------------------------------------------------------ models

    [TestMethod]
    public void ConfigRoundTripsThroughJson()
    {
        var config = new AutomationConfig();
        config.Rules.Add(new AddressRule { Name = "Home", Adapter = AdapterSpec.Parse("kind:wifi"), AdapterLabel = "Wi-Fi",
            Match = new NetworkMatch(MatchKind.Ssid, "Home Net ✓"), Policy = RulePolicy.Fixed, FixedAddress = Mac("02AABBCCDDEE") });
        config.Rules.Add(new AddressRule { Name = "Work", Adapter = AdapterSpec.Parse(WifiId), Match = new NetworkMatch(MatchKind.GatewayMac, "00-11-22-33-44-55"),
            Policy = RulePolicy.Random, Mode = "brand:apple", Force02 = true });
        config.Schedules.Add(new ScheduleEntry { Name = "Nightly", Adapter = AdapterSpec.Parse("kind:physical"), On = ScheduleTrigger.Parse("every:6h"), Mode = "vendor" });
        config.Agent.IntervalSeconds = 45;
        config.Validate();

        var read = AutomationConfig.FromJson(config.ToJson());
        Assert.AreEqual(2, read.Rules.Count);
        Assert.AreEqual("Home Net ✓", read.Rules[0].Match.Value);
        Assert.AreEqual("02AABBCCDDEE", read.Rules[0].FixedAddress!.ToString());
        Assert.AreEqual(RulePolicy.Random, read.Rules[1].Policy);
        Assert.AreEqual("brand:apple", read.Rules[1].Mode);
        Assert.IsTrue(read.Rules[1].Force02);
        Assert.AreEqual("every:6h", read.Schedules[0].On.ToString());
        Assert.AreEqual(45, read.Agent.IntervalSeconds);
    }

    [TestMethod]
    public void ConfigRefusesDamagedOrUnsafeContent()
    {
        foreach (var json in new[]
        {
            "not json", "[]", "{\"version\":99}", "{\"version\":1,\"rules\":[{\"name\":\"x\"}]}",
            "{\"version\":1,\"rules\":[{\"name\":\"bad/name\",\"adapter\":\"kind:wifi\",\"policy\":\"stable\",\"match\":{\"kind\":\"any\"}}]}",
            "{\"version\":1,\"rules\":[{\"name\":\"a\",\"adapter\":\"kind:wifi\",\"policy\":\"fixed\",\"match\":{\"kind\":\"any\"}}]}",
            "{\"version\":1,\"rules\":[{\"name\":\"a\",\"adapter\":\"kind:wifi\",\"policy\":\"fixed\",\"mac\":\"01005E000001\",\"match\":{\"kind\":\"any\"}}]}",
            "{\"version\":1,\"rules\":[{\"name\":\"a\",\"adapter\":\"kind:bluetooth\",\"policy\":\"stable\",\"match\":{\"kind\":\"any\"}}]}",
            "{\"version\":1,\"rules\":[{\"name\":\"a\",\"adapter\":\"kind:wifi\",\"policy\":\"random\",\"mode\":\"nonsense\",\"match\":{\"kind\":\"any\"}}]}",
            "{\"version\":1,\"schedules\":[{\"name\":\"a\",\"adapter\":\"kind:wifi\",\"on\":\"every:1m\"}]}",
            "{\"version\":1,\"agent\":{\"intervalSeconds\":1}}",
        })
        {
            Assert.ThrowsException<InvalidDataException>(() => AutomationConfig.FromJson(json), json);
        }

        Assert.ThrowsException<InvalidDataException>(() => AutomationConfig.FromJson(new string(' ', AutomationConfig.MaximumBytes + 1)));
    }

    [TestMethod]
    public void ConfigRejectsDuplicateNamesAndTooManyEntries()
    {
        var config = new AutomationConfig();
        config.Rules.Add(Rule("Same", "kind:wifi", RulePolicy.Stable));
        config.Rules.Add(Rule("same", "kind:ethernet", RulePolicy.Stable));
        Assert.ThrowsException<FormatException>(config.Validate);

        var many = new AutomationConfig();
        for (var i = 0; i <= AutomationConfig.MaximumRules; i++)
        {
            many.Rules.Add(Rule("r" + i, "kind:wifi", RulePolicy.Stable));
        }

        Assert.ThrowsException<FormatException>(many.Validate);
    }

    [TestMethod]
    public void NamesAndSsidsAreChecked()
    {
        Assert.AreEqual("Home 1", AutomationConfig.CheckName(" Home 1 ", "rule"));
        foreach (var bad in new[] { "", " ", "-x", "a/b", new string('a', 41), "a\"b" })
        {
            Assert.ThrowsException<FormatException>(() => AutomationConfig.CheckName(bad, "rule"), bad);
        }

        AutomationConfig.CheckSsid("My café");
        Assert.ThrowsException<FormatException>(() => AutomationConfig.CheckSsid(""));
        Assert.ThrowsException<FormatException>(() => AutomationConfig.CheckSsid(new string('a', 33)));
        Assert.ThrowsException<FormatException>(() => AutomationConfig.CheckSsid("tab\there"));
    }

    [TestMethod]
    public void AdapterSpecsMatchKindsAndGuids()
    {
        var wifi = AdapterSpec.Parse("KIND:WiFi");
        Assert.AreEqual("kind:wifi", wifi.Text);
        Assert.IsTrue(wifi.Matches(Wifi("x")));
        Assert.IsFalse(wifi.Matches(Ethernet(null)));
        Assert.IsTrue(AdapterSpec.Parse("kind:physical").Matches(Ethernet(null)));
        Assert.IsFalse(AdapterSpec.Parse("kind:physical").Matches(new AdapterObservation { Id = "{33333333-3333-3333-3333-333333333333}", Kind = AdapterKind.Virtual }));

        var byId = AdapterSpec.Parse("11111111-1111-1111-1111-111111111111");
        Assert.AreEqual(WifiId, byId.Text);
        Assert.IsTrue(byId.Matches(Wifi("x")));
        Assert.IsFalse(byId.Matches(Ethernet(null)));
        Assert.ThrowsException<FormatException>(() => AdapterSpec.Parse("Wi-Fi"));
        Assert.ThrowsException<FormatException>(() => AdapterSpec.Parse(""));
    }

    [TestMethod]
    public void TriggersParseAndKeepLimits()
    {
        Assert.AreEqual(TriggerKind.Boot, ScheduleTrigger.Parse("BOOT").Kind);
        Assert.AreEqual(TriggerKind.Logon, ScheduleTrigger.Parse("logon").Kind);
        Assert.AreEqual(TimeSpan.FromHours(6), ScheduleTrigger.Parse("every:6h").Interval);
        Assert.AreEqual(TimeSpan.FromMinutes(90), ScheduleTrigger.Parse("every:90m").Interval);
        Assert.AreEqual("every:2d", ScheduleTrigger.Parse("every:2d").ToString());
        Assert.AreEqual("every:90m", ScheduleTrigger.Parse("every:90m").ToString());
        foreach (var bad in new[] { "", "daily", "every:", "every:6", "every:14m", "every:366d", "every:0h", "every:-1h", "every:6h30m" })
        {
            Assert.ThrowsException<FormatException>(() => ScheduleTrigger.Parse(bad), bad);
        }
    }

    // ------------------------------------------------------------ stable addresses

    [TestMethod]
    public void StableAddressIsRepeatableAndPerNetworkAndPrivate()
    {
        var home = StableAddress.Derive(Secret, WifiId, "ssid:Home");
        Assert.AreEqual(home.ToString(), StableAddress.Derive(Secret, WifiId.ToLowerInvariant(), "ssid:Home").ToString());
        Assert.AreNotEqual(home.ToString(), StableAddress.Derive(Secret, WifiId, "ssid:Work").ToString());
        Assert.AreNotEqual(home.ToString(), StableAddress.Derive(Secret, EthId, "ssid:Home").ToString());
        var other = Secret.ToArray();
        other[0] ^= 1;
        Assert.AreNotEqual(home.ToString(), StableAddress.Derive(other, WifiId, "ssid:Home").ToString());

        for (var i = 0; i < 200; i++)
        {
            var text = StableAddress.Derive(Secret, WifiId, "ssid:Net" + i).ToString();
            var first = Convert.ToByte(text.Substring(0, 2), 16);
            Assert.AreEqual(0x02, first & 0x03, text);
            StringAssert.Matches(text.Substring(1, 1), new System.Text.RegularExpressions.Regex("[26AE]"));
        }
    }

    // ------------------------------------------------------------------- rules

    private static RuleDecision Decide(IReadOnlyList<AddressRule> rules, AdapterObservation adapter, AdapterState? state = null, DateTime? now = null)
        => RuleEngine.Decide(rules, adapter, state ?? new AdapterState(), now ?? T0, () => Secret, _ => Mac("02AAAAAAAA01"));

    [TestMethod]
    public void FixedRuleAppliesOnlyWhenTheAddressDiffers()
    {
        var rules = new[] { Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE") };
        var apply = Decide(rules, Wifi("Home"));
        Assert.AreEqual(DecisionKind.Apply, apply.Kind);
        Assert.AreEqual("02AABBCCDDEE", apply.Target!.ToString());
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home", live: "02AABBCCDDEE")).Kind);
    }

    [TestMethod]
    public void StableRuleWaitsForTheNetworkThenUsesItsOwnAddress()
    {
        var rules = new[] { Rule("stable", "kind:wifi", RulePolicy.Stable) };
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi(null)).Kind);
        var home = Decide(rules, Wifi("Home"));
        var work = Decide(rules, Wifi("Work"));
        Assert.AreEqual(DecisionKind.Apply, home.Kind);
        Assert.AreEqual(StableAddress.Derive(Secret, WifiId, "ssid:Home").ToString(), home.Target!.ToString());
        Assert.AreNotEqual(home.Target.ToString(), work.Target!.ToString());
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home", live: home.Target.ToString())).Kind);

        var noKey = RuleEngine.Decide(rules, Wifi("Home"), new AdapterState(), T0, () => null, _ => Mac("02AAAAAAAA01"));
        Assert.AreEqual(DecisionKind.None, noKey.Kind);
        StringAssert.Contains(noKey.Reason, "machine key");
    }

    [TestMethod]
    public void EthernetIsRecognizedByTheRoutersAddress()
    {
        var rules = new[] { Rule("lan", "kind:ethernet", RulePolicy.Stable) };
        var decision = Decide(rules, Ethernet("00-11-22-33-44-55"));
        Assert.AreEqual(StableAddress.Derive(Secret, EthId, "gw:00-11-22-33-44-55").ToString(), decision.Target!.ToString());
        Assert.AreEqual(DecisionKind.None, Decide(rules, Ethernet(null)).Kind);
    }

    [TestMethod]
    public void NetworkSpecificRulesBeatAnyNetworkRulesAndDisabledRulesAreIgnored()
    {
        var rules = new[]
        {
            Rule("anywhere", "kind:wifi", RulePolicy.Stable),
            Rule("cafe", "kind:wifi", RulePolicy.Fixed, new NetworkMatch(MatchKind.Ssid, "Cafe"), "02CAFE000001"),
            Rule("off", "kind:wifi", RulePolicy.Fixed, new NetworkMatch(MatchKind.Ssid, "Home"), "02DEAD000001"),
        };
        rules[2].Enabled = false;
        Assert.AreEqual("02CAFE000001", Decide(rules, Wifi("Cafe")).Target!.ToString());
        Assert.AreEqual("cafe", Decide(rules, Wifi("Cafe")).Rule!.Name);
        Assert.AreEqual("anywhere", Decide(rules, Wifi("Home")).Rule!.Name);
        Assert.AreEqual("anywhere", Decide(rules, Wifi("cafe")).Rule!.Name, "SSIDs are case-sensitive");
        Assert.AreEqual("No rule covers this adapter".ToLowerInvariant(), Decide(rules, Ethernet("00-11-22-33-44-55")).Reason.ToLowerInvariant());
    }

    [TestMethod]
    public void RandomRuleRunsOncePerConnection()
    {
        var rules = new[] { Rule("rnd", "kind:wifi", RulePolicy.Random) };
        var state = new AdapterState();
        var first = Decide(rules, Wifi("Home"), state);
        Assert.AreEqual(DecisionKind.Apply, first.Kind);
        state.Absorb(Wifi("Home", live: "02AAAAAAAA01"), T0);
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home", live: "02AAAAAAAA01"), state, T0.AddSeconds(30)).Kind);

        // The adapter restarted by the agent itself is not a new connection.
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi(null, connected: false), state, T0.AddSeconds(31)).Kind);
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home", live: "02AAAAAAAA01"), state, T0.AddSeconds(40)).Kind);

        // A real reconnect later, or a move to another network, is.
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi(null, connected: false), state, T0.AddMinutes(10)).Kind);
        Assert.AreEqual(DecisionKind.Apply, Decide(rules, Wifi("Home", live: "02AAAAAAAA01"), state, T0.AddMinutes(11)).Kind);
        state.Absorb(Wifi("Home"), T0.AddMinutes(11));
        Assert.AreEqual(DecisionKind.Apply, Decide(rules, Wifi("Work", live: "02AAAAAAAA01"), state, T0.AddMinutes(12)).Kind);
    }

    [TestMethod]
    public void LearningTheNetworkLaterIsNotANewConnection()
    {
        var rules = new[] { Rule("rnd", "kind:ethernet", RulePolicy.Random) };
        var state = new AdapterState();
        Assert.AreEqual(DecisionKind.Apply, Decide(rules, Ethernet(null), state).Kind);
        state.Absorb(Ethernet(null, "02AAAAAAAA01"), T0);
        Assert.AreEqual(DecisionKind.None, Decide(rules, Ethernet("00-11-22-33-44-55", "02AAAAAAAA01"), state, T0.AddSeconds(10)).Kind);
    }

    [TestMethod]
    public void FactoryRuleRestoresOnlyWhenChanged()
    {
        var rules = new[] { Rule("orig", "kind:wifi", RulePolicy.Factory) };
        Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home")).Kind);
        var decision = Decide(rules, Wifi("Home", live: "02AAAAAAAA01"));
        Assert.AreEqual(DecisionKind.Restore, decision.Kind);
        Assert.AreEqual("525400AABB01", decision.Target!.ToString());
    }

    [TestMethod]
    public void FailuresBackOffAndThenStopRetryingTheSameThing()
    {
        var rules = new[] { Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE") };
        var state = new AdapterState();
        var now = T0;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var decision = Decide(rules, Wifi("Home"), state, now);
            Assert.AreEqual(DecisionKind.Apply, decision.Kind, "attempt " + attempt);
            state.RecordAttempt(decision, false, now);
            Assert.AreEqual(DecisionKind.None, Decide(rules, Wifi("Home"), state, now.AddSeconds(30)).Kind, "backing off");
            now = now.AddHours(2);
            state.ChangesUtc.Clear();
        }

        var refused = Decide(rules, Wifi("Home"), state, now);
        Assert.AreEqual(DecisionKind.None, refused.Kind);
        StringAssert.Contains(refused.Reason, "refused");

        // A different network or rule is a new question.
        var changed = new[] { Rule("fix2", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE") };
        state.BackoffUntilUtc = null;
        Assert.AreEqual(DecisionKind.Apply, Decide(changed, Wifi("Home"), state, now).Kind);
    }

    [TestMethod]
    public void TooManyChangesInAShortTimePauseTheRule()
    {
        var rules = new[] { Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE") };
        var state = new AdapterState();
        for (var i = 0; i < AdapterState.MaximumChangesPerWindow; i++)
        {
            state.RecordAttempt(new RuleDecision { Key = "k" }, true, T0.AddMinutes(i));
        }

        var paused = Decide(rules, Wifi("Home"), state, T0.AddMinutes(4));
        Assert.AreEqual(DecisionKind.None, paused.Kind);
        StringAssert.Contains(paused.Reason, "paused");
        Assert.AreEqual(DecisionKind.Apply, Decide(rules, Wifi("Home"), state, T0.AddMinutes(30)).Kind);
    }

    // --------------------------------------------------------------- schedules

    [TestMethod]
    public void SchedulesFireOnTheirTriggers()
    {
        var boot = new ScheduleEntry { Name = "b", On = ScheduleTrigger.Parse("boot"), CreatedUtc = T0 };
        var logon = new ScheduleEntry { Name = "l", On = ScheduleTrigger.Parse("logon"), CreatedUtc = T0 };
        var hourly = new ScheduleEntry { Name = "h", On = ScheduleTrigger.Parse("every:1h"), CreatedUtc = T0 };
        var off = new ScheduleEntry { Name = "o", On = ScheduleTrigger.Parse("boot"), Enabled = false, CreatedUtc = T0 };
        var all = new[] { boot, logon, hourly, off };
        var none = new Dictionary<string, DateTime>();

        CollectionAssert.AreEqual(new[] { "b" }, ScheduleEngine.Due(all, AgentEvent.Boot, T0, none).Select(s => s.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "l" }, ScheduleEngine.Due(all, AgentEvent.Logon, T0, none).Select(s => s.Name).ToArray());
        Assert.AreEqual(0, ScheduleEngine.Due(all, AgentEvent.Tick, T0.AddMinutes(59), none).Count);
        CollectionAssert.AreEqual(new[] { "h" }, ScheduleEngine.Due(all, AgentEvent.Tick, T0.AddMinutes(61), none).Select(s => s.Name).ToArray());
        var ran = new Dictionary<string, DateTime> { ["h"] = T0.AddMinutes(61) };
        Assert.AreEqual(0, ScheduleEngine.Due(all, AgentEvent.Tick, T0.AddMinutes(100), ran).Count);
        Assert.AreEqual(1, ScheduleEngine.Due(all, AgentEvent.Tick, T0.AddMinutes(122), ran).Count);
    }

    // ------------------------------------------------------------------- agent

    private sealed class FakeHost : IAgentHost
    {
        public DateTime Now = T0;
        public List<AdapterObservation> Adapters = new List<AdapterObservation>();
        public AutomationConfig Config = new AutomationConfig();
        public DateTime Stamp = T0;
        public Exception? ConfigError;
        public bool Hotspot;
        public bool PassBusy;
        public bool FailChanges;
        public Action? OnChange;
        public Exception? PauseError;
        public AgentStateFile State = new AgentStateFile();
        public List<(string Id, string Target, string Source, string Action)> Changes = new List<(string, string, string, string)>();
        public List<string> Restores = new List<string>();
        public List<string> Logs = new List<string>();
        public int Counter;

        public DateTime UtcNow => Now;
        public string BootId => "boot-1";
        public PauseStatus PauseSetting = new PauseStatus(PauseMode.None);
        public PauseStatus Pause => PauseError is null ? PauseSetting : throw PauseError;
        public DateTime ConfigStamp => Stamp;
        public IReadOnlyList<AdapterObservation> Observe() => Adapters.ToList();
        public AdapterObservation? WaitForReconnect(string adapterId, TimeSpan timeout) => Adapters.FirstOrDefault(a => a.Id == adapterId);
        public MacAddress RandomAddress(AdapterObservation adapter, string mode, bool force02) => Mac("02" + (++Counter).ToString("X10"));
        public bool HotspotActive() => Hotspot;
        public byte[]? Secret() => Secret_;
        public AgentStateFile LoadState() => State;
        public void SaveState(AgentStateFile state) => State = state;
        public void Log(string level, string message) => Logs.Add(level + ": " + message);
        public IDisposable? EnterPass() => PassBusy ? null : new Pass();
        public ISet<string> ConnectedIds() => new HashSet<string>(Adapters.Where(a => a.Connected).Select(a => a.Id), StringComparer.OrdinalIgnoreCase);

        private static readonly byte[] Secret_ = AutomationTests.Secret;

        public AutomationConfig LoadConfig()
        {
            if (ConfigError is not null)
            {
                throw ConfigError;
            }

            return Config;
        }

        public MacOperationResult Change(AdapterObservation adapter, MacAddress target, string source, string action, int rollbackSeconds)
        {
            Changes.Add((adapter.Id, target.ToString(), source, action));
            OnChange?.Invoke();
            if (FailChanges)
            {
                return new MacOperationResult { Success = false, Code = MacResultCodes.NotApplied, Message = "the driver ignored it" };
            }

            adapter.Live = target;
            return new MacOperationResult { Success = true, Code = MacResultCodes.Ok, Message = adapter.Name + " now uses " + target, Live = target };
        }

        public MacOperationResult Restore(AdapterObservation adapter, string source)
        {
            Restores.Add(adapter.Id);
            adapter.Live = adapter.Factory;
            return new MacOperationResult { Success = true, Code = MacResultCodes.Ok, Message = "restored", Live = adapter.Live };
        }

        private sealed class Pass : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    [TestMethod]
    public void AgentAppliesAStableAddressPerNetworkAndSettlesDown()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("priv", "kind:wifi", RulePolicy.Stable));
        var wifi = Wifi("Home");
        host.Adapters.Add(wifi);
        var runner = new AgentRunner(host);

        var first = runner.Tick(AgentEvent.Boot);
        Assert.AreEqual(1, first.Changes);
        Assert.AreEqual(StableAddress.Derive(Secret, WifiId, "ssid:Home").ToString(), wifi.Live!.ToString());
        Assert.AreEqual("rule", host.Changes[0].Source);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes, "nothing more to do");

        wifi.Identity = new NetworkIdentity("Work", null);
        host.Now = T0.AddMinutes(20);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Tick).Changes);
        Assert.AreEqual(StableAddress.Derive(Secret, WifiId, "ssid:Work").ToString(), wifi.Live!.ToString());

        wifi.Identity = new NetworkIdentity("Home", null);
        host.Now = T0.AddMinutes(40);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Tick).Changes);
        Assert.AreEqual(StableAddress.Derive(Secret, WifiId, "ssid:Home").ToString(), wifi.Live!.ToString(), "Home gets its old address back");
        Assert.AreEqual(T0.AddMinutes(40), host.State.LastTickUtc);
    }

    [TestMethod]
    public void AgentRandomizesOncePerConnectionWithoutLooping()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("rnd", "kind:ethernet", RulePolicy.Random));
        var eth = Ethernet("00-11-22-33-44-55");
        host.Adapters.Add(eth);
        var runner = new AgentRunner(host);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Boot).Changes);
        for (var i = 1; i <= 5; i++)
        {
            host.Now = T0.AddSeconds(30 * i);
            Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes);
        }

        // Cable out and back in: a new connection.
        eth.Connected = false;
        eth.Identity = NetworkIdentity.None;
        host.Now = T0.AddMinutes(20);
        runner.Tick(AgentEvent.Tick);
        eth.Connected = true;
        eth.Identity = new NetworkIdentity(null, "00-11-22-33-44-55");
        host.Now = T0.AddMinutes(21);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Tick).Changes);
        Assert.AreEqual(2, host.Changes.Count);
    }

    [TestMethod]
    public void AQuickReconnectBetweenPassesIsStillANewConnection()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("rnd", "kind:ethernet", RulePolicy.Random));
        var eth = Ethernet("00-11-22-33-44-55");
        host.Adapters.Add(eth);
        var runner = new AgentRunner(host);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Boot).Changes);
        host.Now = T0.AddMinutes(10);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes);

        // The cable is pulled and plugged back in between two passes: only the network-change snapshot saw it down.
        eth.Connected = false;
        runner.NoteNetworkChange();
        eth.Connected = true;
        host.Now = T0.AddMinutes(11);
        Assert.AreEqual(1, runner.Tick(AgentEvent.Tick).Changes);
        host.Now = T0.AddMinutes(12);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes, "the snapshot is used once");

        // The agent's own restart is not a new connection, even when the snapshot catches it.
        eth.Connected = false;
        runner.NoteNetworkChange();
        eth.Connected = true;
        host.Now = T0.AddMinutes(12).AddSeconds(30);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes);
    }

    [TestMethod]
    public void AgentRestoresTheFactoryAddressForAFactoryRule()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("orig", "kind:wifi", RulePolicy.Factory));
        host.Adapters.Add(Wifi("Home", live: "02AAAAAAAA01"));
        var report = new AgentRunner(host).Tick(AgentEvent.Tick);
        Assert.AreEqual(1, report.Changes);
        CollectionAssert.AreEqual(new[] { WifiId }, host.Restores);
    }

    [TestMethod]
    public void AgentReportsFailuresBacksOffAndRemembersAcrossRestarts()
    {
        var host = new FakeHost { FailChanges = true };
        host.Config.Rules.Add(Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE"));
        host.Adapters.Add(Wifi("Home"));
        var runner = new AgentRunner(host);
        var report = runner.Tick(AgentEvent.Tick);
        Assert.AreEqual(1, report.Failures);
        StringAssert.Contains(report.Messages[0], "did not work");
        Assert.AreEqual(1, host.State.Backoff[WifiId].Failures);

        host.Now = T0.AddSeconds(30);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Failures, "backing off");
        Assert.AreEqual(1, host.Changes.Count);

        // A new agent process starts from the saved backoff.
        var restarted = new AgentRunner(host);
        Assert.AreEqual(0, restarted.Tick(AgentEvent.Tick).Failures);
        Assert.AreEqual(1, host.Changes.Count);
    }

    [TestMethod]
    public void AgentLeavesWifiAloneWhileMobileHotspotIsOn()
    {
        var host = new FakeHost { Hotspot = true };
        host.Config.Rules.Add(Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE"));
        host.Adapters.Add(Wifi("Home"));
        host.Adapters.Add(Ethernet("00-11-22-33-44-55"));
        host.Config.Rules.Add(Rule("eth", "kind:ethernet", RulePolicy.Fixed, mac: "02AABBCCDDEF"));
        var report = new AgentRunner(host).Tick(AgentEvent.Tick);
        Assert.AreEqual(1, report.Changes);
        Assert.AreEqual(EthId, host.Changes.Single().Id);
        Assert.IsTrue(report.Messages.Any(m => m.Contains("Mobile Hotspot")));
    }

    [TestMethod]
    public void SchedulesRunWhenDueSkipAdaptersACoveredByARuleAndAreRemembered()
    {
        var host = new FakeHost();
        host.Config.Schedules.Add(new ScheduleEntry { Name = "nightly", Adapter = AdapterSpec.Parse("kind:physical"), On = ScheduleTrigger.Parse("every:1h"), CreatedUtc = T0 });
        host.Config.Schedules.Add(new ScheduleEntry { Name = "atboot", Adapter = AdapterSpec.Parse("kind:wifi"), On = ScheduleTrigger.Parse("boot"), CreatedUtc = T0 });
        host.Config.Rules.Add(Rule("lan", "kind:ethernet", RulePolicy.Fixed, mac: "02AABBCCDDEF"));
        host.Adapters.Add(Wifi("Home"));
        host.Adapters.Add(Ethernet("00-11-22-33-44-55", live: "02AABBCCDDEF"));
        var runner = new AgentRunner(host);

        var boot = runner.Tick(AgentEvent.Boot);
        Assert.AreEqual(1, boot.Changes, "the boot schedule changed the Wi-Fi adapter");
        Assert.AreEqual("schedule", host.Changes.Single().Source);
        Assert.AreEqual("boot-1", host.State.LastBootId);

        host.Now = T0.AddMinutes(61);
        var hourly = runner.Tick(AgentEvent.Tick);
        Assert.AreEqual(1, hourly.Changes, "the hourly schedule changed Wi-Fi and skipped Ethernet");
        Assert.IsTrue(hourly.Messages.Any(m => m.Contains("a rule covers this adapter")));
        Assert.AreEqual(T0.AddMinutes(61), host.State.ScheduleLastRunUtc["nightly"]);
        host.Now = T0.AddMinutes(90);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes);
    }

    [TestMethod]
    public void ScheduleRunNowIgnoresTheTrigger()
    {
        var host = new FakeHost();
        host.Config.Schedules.Add(new ScheduleEntry { Name = "later", Adapter = AdapterSpec.Parse("kind:wifi"), On = ScheduleTrigger.Parse("every:24h"), CreatedUtc = T0 });
        host.Adapters.Add(Wifi("Home"));
        var runner = new AgentRunner(host);
        Assert.AreEqual(1, runner.RunScheduleNow("later").Changes);
        Assert.ThrowsException<DzmacException>(() => runner.RunScheduleNow("missing"));
    }

    [TestMethod]
    public void AgentKeepsTheLastGoodConfigurationWhenTheFileIsDamaged()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE"));
        var wifi = Wifi("Home", live: "02AABBCCDDEE");
        host.Adapters.Add(wifi);
        var runner = new AgentRunner(host);
        runner.Tick(AgentEvent.Tick);

        host.ConfigError = new InvalidDataException("bad file");
        host.Stamp = T0.AddMinutes(1);
        host.Now = T0.AddMinutes(1);
        wifi.Live = Mac("525400AABB01");
        var report = runner.Tick(AgentEvent.Tick);
        Assert.AreEqual(1, report.Changes, "the previous rule still applies");
        Assert.AreEqual(1, report.Messages.Count(m => m.Contains("could not be read")));

        wifi.Live = Mac("525400AABB02");
        host.Now = T0.AddMinutes(10);
        var again = runner.Tick(AgentEvent.Tick);
        Assert.AreEqual(0, again.Messages.Count(m => m.Contains("could not be read")), "reported once");
    }

    [TestMethod]
    public void AnOverlappingPassIsSkipped()
    {
        var host = new FakeHost { PassBusy = true };
        host.Config.Rules.Add(Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE"));
        host.Adapters.Add(Wifi("Home"));
        var report = new AgentRunner(host).Tick(AgentEvent.Tick);
        Assert.AreEqual(0, host.Changes.Count);
        StringAssert.Contains(report.Messages.Single(), "skipped");
    }

    [TestMethod]
    public void PlanShowsADecisionWithoutChangingAnything()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("fix", "kind:wifi", RulePolicy.Fixed, mac: "02AABBCCDDEE"));
        var wifi = Wifi("Home");
        host.Adapters.Add(wifi);
        var decision = new AgentRunner(host).Plan(wifi);
        Assert.AreEqual(DecisionKind.Apply, decision.Kind);
        Assert.AreEqual(0, host.Changes.Count);
        Assert.AreEqual("525400AABB01", wifi.Live!.ToString());
    }

    [TestMethod]
    public void PauseBlocksAllPassesAndManualSchedulesWithoutConsumingTheInterval()
    {
        var host = new FakeHost { PauseSetting = new PauseStatus(PauseMode.UntilResumed), Now = T0.AddHours(3) };
        host.State.ScheduleLastRunUtc["hourly"] = T0;
        host.State.LastMessage = "previous";
        host.Config.Rules.Add(Rule("home", "kind:wifi", RulePolicy.Stable));
        host.Config.Schedules.Add(new ScheduleEntry { Name = "hourly", Adapter = AdapterSpec.Parse("kind:ethernet"), On = ScheduleTrigger.Parse("every:1h"), CreatedUtc = T0 });
        host.Adapters.Add(Wifi("Home"));
        host.Adapters.Add(Ethernet("00-11-22-33-44-55"));
        var runner = new AgentRunner(host);
        foreach (var evt in new[] { AgentEvent.Boot, AgentEvent.Logon, AgentEvent.Tick })
        {
            var report = runner.Tick(evt);
            Assert.IsTrue(report.Paused);
            Assert.AreEqual(0, report.Changes);
        }

        Assert.IsTrue(runner.RunScheduleNow("hourly").Paused);
        Assert.AreEqual(0, host.Changes.Count);
        Assert.AreEqual("previous", host.State.LastMessage);
        Assert.AreEqual(T0, host.State.ScheduleLastRunUtc["hourly"]);
        Assert.AreEqual(host.BootId, host.State.LastBootId);
        Assert.AreEqual(DecisionKind.Apply, runner.Plan(host.Adapters[0]).Kind);

        host.PauseSetting = new PauseStatus(PauseMode.None);
        Assert.AreEqual(2, runner.Tick(AgentEvent.Tick).Changes);
        Assert.AreEqual(host.Now, host.State.ScheduleLastRunUtc["hourly"]);
        Assert.AreEqual(0, runner.Tick(AgentEvent.Tick).Changes);
    }

    [TestMethod]
    public void ANewPausePreventsFurtherChangesInTheSamePass()
    {
        var host = new FakeHost();
        host.Config.Rules.Add(Rule("home", "kind:wifi", RulePolicy.Stable));
        host.Config.Schedules.Add(new ScheduleEntry { Name = "startup", Adapter = AdapterSpec.Parse("kind:ethernet"), On = ScheduleTrigger.Parse("boot") });
        host.Adapters.Add(Ethernet("00-11-22-33-44-55"));
        host.Adapters.Add(Wifi("Home"));
        host.OnChange = () => host.PauseSetting = new PauseStatus(PauseMode.UntilResumed);
        var report = new AgentRunner(host).Tick(AgentEvent.Boot);
        Assert.IsTrue(report.Paused);
        Assert.AreEqual(1, host.Changes.Count);
        Assert.AreEqual("schedule", host.Changes[0].Source);
    }

    [TestMethod]
    public void DamagedPauseStateBlocksChangesAndReportsTheProblem()
    {
        var host = new FakeHost { PauseError = new InvalidDataException("damaged marker") };
        host.Config.Rules.Add(Rule("home", "kind:wifi", RulePolicy.Stable));
        host.Adapters.Add(Wifi("Home"));
        var report = new AgentRunner(host).Tick(AgentEvent.Tick);
        Assert.IsTrue(report.Paused);
        Assert.AreEqual(1, report.Failures);
        StringAssert.Contains(report.Messages.Single(), "damaged marker");
        Assert.AreEqual(0, host.Changes.Count);
    }

    private static void InTemporaryStore(Action test)
    {
        var previous = AutomationStore.Folder;
        var elevated = CliContext.IsElevatedCheck;
        var originalSession = AutomationPause.SessionId;
        var folder = Path.Combine(Path.GetTempPath(), "openmac-pause-" + Guid.NewGuid().ToString("N"));
        try
        {
            AutomationStore.Folder = folder;
            var session = Guid.NewGuid();
            AutomationPause.SessionId = _ => session;
            test();
        }
        finally
        {
            AutomationPause.SessionId = originalSession;
            AutomationStore.Folder = previous;
            CliContext.IsElevatedCheck = elevated;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void PauseUsesUtcAndTheWindowsBootSessionIndependentlyOfAgentState()
    {
        InTemporaryStore(() =>
        {
            var boot = Guid.NewGuid();
            Assert.IsFalse(AutomationPause.GetStatus().IsPaused);
            AutomationPause.Set(PauseMode.OneHour, T0, () => boot);
            Assert.AreEqual(T0.AddHours(1), AutomationPause.Read(T0, () => boot).UntilUtc);
            Assert.IsTrue(AutomationPause.Read(T0.AddMinutes(59), Guid.NewGuid).IsPaused);
            Assert.IsFalse(AutomationPause.Read(T0.AddHours(1), () => boot).IsPaused);
            AutomationPause.Set(PauseMode.UntilRestart, T0, () => boot);
            Assert.IsTrue(AutomationPause.Read(T0.AddDays(1), () => boot).IsPaused);
            Assert.IsFalse(AutomationPause.Read(T0, Guid.NewGuid).IsPaused);

            AutomationPause.Set(PauseMode.UntilResumed);
            AutomationStore.Update(config => config.Rules.Add(Rule("home", "kind:wifi", RulePolicy.Stable)));
            AutomationStore.SaveState(new AgentStateFile { LastMessage = "recent action" });
            Assert.IsTrue(AutomationPause.Read(T0.AddYears(1), Guid.NewGuid).IsPaused);
            File.WriteAllText(AutomationPause.PausePath, "bad");
            Assert.ThrowsException<InvalidDataException>(() => AutomationPause.GetStatus());
            AutomationPause.Set(PauseMode.None);
            Assert.IsFalse(AutomationPause.GetStatus().IsPaused);
            Assert.AreEqual("home", AutomationStore.Load().Rules.Single().Name);
            Assert.AreEqual("recent action", AutomationStore.LoadState().LastMessage);
        });
    }

    [TestMethod]
    public void RestartPauseExpiresWhenWindowsDropsTheVolatileKeyAndStatusStaysReadOnly()
    {
        InTemporaryStore(() =>
        {
            var token = Guid.Empty;
            var creations = 0;
            AutomationPause.SessionId = create =>
            {
                if (create)
                {
                    creations++;
                    token = Guid.NewGuid();
                }
                return token;
            };
            AutomationPause.Set(PauseMode.UntilRestart);
            Assert.IsTrue(AutomationPause.GetStatus().IsPaused);
            token = Guid.Empty;
            Assert.IsFalse(AutomationPause.GetStatus().IsPaused);
            Assert.IsFalse(AutomationPause.GetStatus().IsPaused);
            Assert.AreEqual(1, creations);
            AutomationPause.Set(PauseMode.UntilRestart);
            Assert.IsTrue(AutomationPause.GetStatus().IsPaused);
        });
    }

    [TestMethod]
    public void PauseCommandsRequireElevationAndRespectDryRun()
    {
        InTemporaryStore(() =>
        {
            CliContext.IsElevatedCheck = () => false;
            Assert.AreEqual(5, Cli("agent", "pause", "1h").Exit);
            Assert.AreEqual(5, Cli("agent", "resume").Exit);
            Assert.AreEqual(0, Cli("agent", "pause", "1h", "--dry-run").Exit);
            Assert.IsFalse(Directory.Exists(AutomationStore.Folder));

            CliContext.IsElevatedCheck = () => true;
            foreach (var mode in new[] { "1h", "restart", "indefinite" })
            {
                var result = Cli("agent", "pause", mode, "--json");
                Assert.AreEqual(0, result.Exit, result.Out + result.Err);
                StringAssert.Contains(result.Out, "\"pauseMode\":\"" + mode + "\"");
                Assert.IsTrue(AutomationPause.GetStatus().IsPaused);
            }
            Assert.AreEqual(0, Cli("agent", "resume", "--dry-run").Exit);
            Assert.IsTrue(AutomationPause.GetStatus().IsPaused);
            StringAssert.Contains(Cli("agent", "resume", "--json").Out, "\"paused\":false");
            Assert.IsFalse(AutomationPause.GetStatus().IsPaused);
        });
    }

    [TestMethod]
    public void ConcurrentConfigurationEditsKeepBothChangesAndDoNotResetThePause()
    {
        InTemporaryStore(() =>
        {
            AutomationPause.Set(PauseMode.UntilResumed);
            System.Threading.Tasks.Parallel.For(0, 8, index =>
                AutomationStore.Update(config => config.Schedules.Add(new ScheduleEntry
                {
                    Name = "Schedule" + index, Adapter = AdapterSpec.Parse("kind:wifi"), On = ScheduleTrigger.Parse("boot")
                })));
            Assert.AreEqual(8, AutomationStore.Load().Schedules.Count);
            Assert.IsTrue(AutomationPause.GetStatus().IsPaused);
            Assert.ThrowsException<InvalidOperationException>(() => AutomationStore.Update(config =>
            {
                config.Schedules.Clear();
                throw new InvalidOperationException();
            }));
            Assert.AreEqual(8, AutomationStore.Load().Schedules.Count);
        });
    }

    // ------------------------------------------------------------------ storage

    [TestMethod]
    public void StoreSavesAtomicallyKeepsABackupAndMakesAStableSecret()
    {
        var folder = Path.Combine(Path.GetTempPath(), "openmac-store-" + Guid.NewGuid().ToString("N"));
        var previous = AutomationStore.Folder;
        var enforce = SecureDirectory.Enforce;
        AutomationStore.Folder = folder;
        SecureDirectory.Enforce = false;
        try
        {
            Assert.AreEqual(0, AutomationStore.Load().Rules.Count);
            var config = new AutomationConfig();
            config.Rules.Add(Rule("one", "kind:wifi", RulePolicy.Stable));
            AutomationStore.Save(config);
            config.Rules.Add(Rule("two", "kind:ethernet", RulePolicy.Stable));
            AutomationStore.Save(config);
            Assert.AreEqual(2, AutomationStore.Load().Rules.Count);
            Assert.IsTrue(File.Exists(AutomationStore.ConfigPath + ".bak"));
            Assert.AreEqual(1, AutomationConfig.FromJson(File.ReadAllText(AutomationStore.ConfigPath + ".bak")).Rules.Count);
            Assert.IsFalse(File.Exists(AutomationStore.ConfigPath + ".tmp"));

            File.WriteAllText(AutomationStore.ConfigPath, "{ damaged");
            Assert.ThrowsException<InvalidDataException>(AutomationStore.Load);

            var secret = AutomationStore.GetOrCreateSecret();
            Assert.AreEqual(32, secret.Length);
            CollectionAssert.AreEqual(secret, AutomationStore.GetOrCreateSecret());
            CollectionAssert.AreEqual(secret, AutomationStore.TryReadSecret());
            File.WriteAllBytes(AutomationStore.SecretPath, new byte[5]);
            Assert.ThrowsException<InvalidDataException>(AutomationStore.GetOrCreateSecret);

            var state = new AgentStateFile { LastBootId = "b", LastTickUtc = T0, LastMessage = "m" };
            state.ScheduleLastRunUtc["s"] = T0;
            state.Backoff[WifiId] = new AdapterBackoff { Failures = 2, UntilUtc = T0.AddMinutes(4), RefusedKey = "k" };
            AutomationStore.SaveState(state);
            var read = AutomationStore.LoadState();
            Assert.AreEqual("b", read.LastBootId);
            Assert.AreEqual(T0, read.ScheduleLastRunUtc["s"]);
            Assert.AreEqual(2, read.Backoff[WifiId].Failures);
            Assert.AreEqual("k", read.Backoff[WifiId].RefusedKey);
            File.WriteAllText(AutomationStore.StatePath, "garbage");
            Assert.IsNull(AutomationStore.LoadState().LastBootId);
        }
        finally
        {
            AutomationStore.Folder = previous;
            SecureDirectory.Enforce = enforce;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [TestMethod]
    public void ProgramsInUserWritableFoldersAreNotSafeToRunAsSystem()
    {
        var windowsProgram = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Assert.IsNull(SecureDirectory.FindUnsafeProgramLocation(windowsProgram));

        var folder = Path.Combine(Path.GetTempPath(), "openmac-unsafe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var program = Path.Combine(folder, "omac.exe");
            File.WriteAllText(program, "x");
            // Run by an ordinary user the file is owned by that user; run elevated it is owned by Administrators but
            // the user's own permission entry still allows changes. Either way it is not safe to run as SYSTEM.
            var problem = SecureDirectory.FindUnsafeProgramLocation(program);
            Assert.IsNotNull(problem);
            StringAssert.Contains(problem!, program);
            StringAssert.Contains(SecureDirectory.FindUnsafeProgramLocation(Path.Combine(folder, "missing.exe")) ?? string.Empty, "does not exist");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void PermissionRulesAreJudgedOnWhatAppliesToTheObjectItself()
    {
        var system = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
        var admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
        var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
        var authenticated = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid, null);
        var both = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
        var none = System.Security.AccessControl.PropagationFlags.None;
        var inheritOnly = System.Security.AccessControl.PropagationFlags.InheritOnly;
        var deny = System.Security.AccessControl.AccessControlType.Deny;
        var rights = System.Security.AccessControl.FileSystemRights.Modify;

        System.Security.AccessControl.DirectorySecurity Build(Action<System.Security.AccessControl.DirectorySecurity> add)
        {
            var security = new System.Security.AccessControl.DirectorySecurity();
            add(security);
            return security;
        }

        System.Security.AccessControl.FileSystemAccessRule Rule(System.Security.Principal.SecurityIdentifier sid,
            System.Security.AccessControl.FileSystemRights r, System.Security.AccessControl.PropagationFlags p,
            System.Security.AccessControl.AccessControlType type = System.Security.AccessControl.AccessControlType.Allow)
            => new System.Security.AccessControl.FileSystemAccessRule(sid, r, both, p, type);

        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(Build(s => { s.AddAccessRule(Rule(system, System.Security.AccessControl.FileSystemRights.FullControl, none)); s.AddAccessRule(Rule(admins, System.Security.AccessControl.FileSystemRights.FullControl, none)); })));
        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(users, System.Security.AccessControl.FileSystemRights.ReadAndExecute, none)))), "read access is fine");
        Assert.IsTrue(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(users, rights, none)))), "users may write");
        Assert.IsTrue(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(authenticated, System.Security.AccessControl.FileSystemRights.AppendData, none)))), "creating subfolders counts");
        Assert.IsTrue(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(users, System.Security.AccessControl.FileSystemRights.ChangePermissions, none)))));
        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(users, rights, inheritOnly)))), "a rule that only passes down to children does not apply here");
        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(Build(s => s.AddAccessRule(Rule(users, rights, none, deny)))), "deny rules never grant");
        Assert.IsTrue(SecureDirectory.HasUntrustedWriter(Build(s => s.SetSecurityDescriptorSddlForm("D:(A;;GW;;;BU)"))), "an unmapped GENERIC_WRITE counts");
        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(Build(s => s.SetSecurityDescriptorSddlForm("D:(A;OICIIO;GW;;;AU)"))), "an inherit-only GENERIC_WRITE, as on C:\\, does not");

        // Above the program only deleting, renaming and permission changes matter, not adding entries.
        var addOnly = Build(s => s.AddAccessRule(Rule(authenticated, System.Security.AccessControl.FileSystemRights.CreateDirectories, none)));
        Assert.IsTrue(SecureDirectory.HasUntrustedWriter(addOnly));
        Assert.IsFalse(SecureDirectory.HasUntrustedWriter(addOnly, System.Security.AccessControl.FileSystemRights.Delete | System.Security.AccessControl.FileSystemRights.DeleteSubdirectoriesAndFiles
            | System.Security.AccessControl.FileSystemRights.ChangePermissions | System.Security.AccessControl.FileSystemRights.TakeOwnership));

        var owned = new System.Security.AccessControl.DirectorySecurity();
        owned.SetOwner(admins);
        Assert.IsTrue(SecureDirectory.IsOwnedByTrusted(owned));
        owned.SetOwner(system);
        Assert.IsTrue(SecureDirectory.IsOwnedByTrusted(owned));
        owned.SetOwner(new System.Security.Principal.SecurityIdentifier("S-1-5-21-1111111111-2222222222-3333333333-1001"));
        Assert.IsFalse(SecureDirectory.IsOwnedByTrusted(owned));
    }

    [TestMethod]
    public void TheMachineFolderIsRefusedWhenAnOrdinaryUserOwnsItAndOthersAreLeftAlone()
    {
        Assert.IsTrue(SecureDirectory.Applies(SecureDirectory.MachineFolder));
        Assert.IsFalse(SecureDirectory.Applies(Path.Combine(Path.GetTempPath(), "somewhere-else")));

        var folder = Path.Combine(Path.GetTempPath(), "openmac-ensure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            SecureDirectory.Ensure(folder);  // not the machine folder: just created, nothing enforced
            var trusted = SecureDirectory.IsOwnedByTrusted(new DirectoryInfo(folder).GetAccessControl());
            if (trusted)
            {
                // Created by an elevated process: the loose inherited permissions are repaired.
                SecureDirectory.EnsureEnforced(folder);
                Assert.IsFalse(SecureDirectory.HasUntrustedWriter(new DirectoryInfo(folder).GetAccessControl()));
            }
            else
            {
                var ex = Assert.ThrowsException<InvalidDataException>(() => SecureDirectory.EnsureEnforced(folder));
                StringAssert.Contains(ex.Message, "owned by a user account");
            }
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (UnauthorizedAccessException)
            {
                // A repaired folder is closed to its creator unless elevated; the temp folder cleanup is best effort.
            }
        }
    }
    // ---------------------------------------------------------- tasks and privacy

    [TestMethod]
    public void TaskDefinitionsRunAsSystemAndEscapePaths()
    {
        var xml = AgentTasks.BuildXml(@"C:\Program Files\Open & MAC\omac.exe", "agent run --service", logon: false);
        var document = new XmlDocument();
        document.LoadXml(xml);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task");
        Assert.AreEqual("S-1-5-18", document.SelectSingleNode("//t:Principal/t:UserId", ns)!.InnerText);
        Assert.AreEqual("HighestAvailable", document.SelectSingleNode("//t:Principal/t:RunLevel", ns)!.InnerText);
        Assert.AreEqual(@"C:\Program Files\Open & MAC\omac.exe", document.SelectSingleNode("//t:Exec/t:Command", ns)!.InnerText);
        Assert.AreEqual("agent run --service", document.SelectSingleNode("//t:Exec/t:Arguments", ns)!.InnerText);
        Assert.IsNotNull(document.SelectSingleNode("//t:BootTrigger", ns));
        Assert.AreEqual("PT0S", document.SelectSingleNode("//t:ExecutionTimeLimit", ns)!.InnerText);

        var logon = new XmlDocument();
        logon.LoadXml(AgentTasks.BuildXml(@"C:\omac.exe", "agent once --event logon --service", logon: true));
        Assert.IsNotNull(logon.SelectSingleNode("//t:LogonTrigger", ns));
        Assert.IsNull(logon.SelectSingleNode("//t:BootTrigger", ns));
    }

    [TestMethod]
    public void ComputerNamesAreValidatedAndRandomNamesLookLikeWindowsOnes()
    {
        Assert.AreEqual("laptop-AB1", PrivacyTools.ValidateHostName(" laptop-AB1 "));
        foreach (var bad in new[] { "", "-a", "a-", "a b", "toolongcomputername", "12345", "a_b", "a.b" })
        {
            Assert.ThrowsException<FormatException>(() => PrivacyTools.ValidateHostName(bad), bad);
        }

        for (var i = 0; i < 50; i++)
        {
            StringAssert.Matches(PrivacyTools.RandomHostName(null), new System.Text.RegularExpressions.Regex("^DESKTOP-[A-Z0-9]{7}$"));
            StringAssert.Matches(PrivacyTools.RandomHostName("laptop"), new System.Text.RegularExpressions.Regex("^LAPTOP-[A-Z0-9]{8}$"));
        }

        Assert.ThrowsException<FormatException>(() => PrivacyTools.RandomHostName("server"));
    }

    [TestMethod]
    public void DuidIsExplainedAndHexRoundTrips()
    {
        var llt = "00010001" + "2C8A1F5B" + "3C18A0247062";
        StringAssert.Contains(PrivacyTools.DescribeDuid(llt), "3C-18-A0-24-70-62");
        StringAssert.Contains(PrivacyTools.DescribeDuid("0003000100112233445566"), "hardware address 00-11-22-33-44-55");
        StringAssert.Contains(PrivacyTools.DescribeDuid("0004" + new string('A', 32)), "random UUID");
        Assert.AreEqual("0A0B0C", PrivacyTools.ToHex(PrivacyTools.FromHex("0a0b0c")));
        Assert.ThrowsException<FormatException>(() => PrivacyTools.FromHex("0A0"));
        Assert.ThrowsException<FormatException>(() => PrivacyTools.FromHex("ZZ"));
    }

    private sealed class FakeClassKeys : IClassKeyStore
    {
        public Dictionary<string, Dictionary<string, string>> Keys = new Dictionary<string, Dictionary<string, string>>
        {
            ["0001"] = new Dictionary<string, string> { ["DriverDesc"] = "Intel(R) Wi-Fi 6 AX201" },
            ["0002"] = new Dictionary<string, string> { ["DriverDesc"] = "Microsoft Wi-Fi Direct Virtual Adapter #2" },
            ["0003"] = new Dictionary<string, string> { ["DriverDesc"] = "Microsoft Hosted Network Virtual Adapter", ["NetworkAddress"] = "AABBCCDDEEFF" },
        };

        public IEnumerable<string> SubKeys() => Keys.Keys;
        public string? GetString(string subKey, string name) => Keys[subKey].TryGetValue(name, out var value) ? value : null;
        public void SetString(string subKey, string name, string value) => Keys[subKey][name] = value;
        public void Delete(string subKey, string name) => Keys[subKey].Remove(name);
    }

    [TestMethod]
    public void HotspotSyncTouchesOnlyTheVirtualAdapters()
    {
        var store = new FakeClassKeys();
        Assert.AreEqual(2, HotspotSync.Find(store).Count);
        var changed = HotspotSync.Sync(store, Mac("02AABBCCDDEE"));
        Assert.AreEqual(2, changed.Count);
        Assert.AreEqual("02AABBCCDDEE", store.Keys["0002"]["NetworkAddress"]);
        Assert.AreEqual("02AABBCCDDEE", store.Keys["0003"]["NetworkAddress"]);
        Assert.IsFalse(store.Keys["0001"].ContainsKey("NetworkAddress"), "the real Wi-Fi adapter is never written");
        Assert.AreEqual(2, HotspotSync.Unsync(store).Count);
        Assert.IsFalse(store.Keys["0002"].ContainsKey("NetworkAddress"));
        Assert.AreEqual(0, HotspotSync.Unsync(store).Count);
    }

    [TestMethod]
    public void HotspotSyncExplainsADriverThatRunsTheHotspotItself()
    {
        StringAssert.Contains(HotspotSync.NotFoundMessage("on"), "its own adapter");
        StringAssert.Contains(HotspotSync.NotFoundMessage("off"), "Turn Mobile Hotspot on");
        StringAssert.Contains(HotspotSync.NotFoundMessage("unavailable"), "Turn Mobile Hotspot on");
    }

    // ----------------------------------------------------------------- commands

    private static (int Exit, string Out, string Err) Cli(params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = CommandRouter.Run(arguments, output, error);
        return (exit, output.ToString().Trim(), error.ToString().Trim());
    }

    [TestMethod]
    public void RuleAndScheduleCommandsValidateTheirArguments()
    {
        foreach (var line in new[]
        {
            "rule add x --adapter kind:wifi --any --dry-run",                                  // no policy
            "rule add x --adapter kind:wifi --stable --dry-run",                               // no network
            "rule add x --adapter kind:wifi --any --stable --random --dry-run",                // two policies
            "rule add x --adapter kind:wifi --ssid A --any --stable --dry-run",                // two networks
            "rule add x --adapter kind:bluetooth --any --stable --dry-run",
            "rule add x --adapter kind:wifi --any --stable --mode vendor --dry-run",           // mode without random
            "rule add x --adapter kind:wifi --any --fixed 01005E000001 --dry-run",
            "rule add x --adapter kind:wifi --any --fixed nonsense --dry-run",
            "rule add x --adapter kind:wifi --gateway-mac 12 --stable --dry-run",
            "rule add x --adapter kind:wifi --any --random --mode bogus --dry-run",
            "rule add bad/name --adapter kind:wifi --any --stable --dry-run",
            "rule frobnicate",
            "rule remove",
            "schedule add x --adapter kind:wifi --dry-run",
            "schedule add x --adapter kind:wifi --on every:5m --dry-run",
            "schedule add x --adapter kind:wifi --on sometimes --dry-run",
            "schedule run x --dry-run --nonsense",
            "agent frobnicate",
            "agent pause",
            "agent pause invalid",
            "agent pause 1h extra",
            "agent resume unexpected",
            "agent pause indefinite --event boot",
            "agent once --event never --dry-run",
            "privacy frobnicate",
            "privacy hostname set --dry-run",
            "privacy hostname set not_valid --dry-run",
            "privacy duid wipe",
            "hotspot frobnicate",
        })
        {
            var (exit, text, error) = Cli(line.Split(' '));
            Assert.AreEqual(2, exit, line + "\n" + text + "\n" + error);
        }
    }

    [TestMethod]
    public void DryRunCommandsPreviewWithoutAnythingChanging()
    {
        foreach (var line in new[]
        {
            "rule add home --adapter kind:wifi --ssid Home --stable --dry-run",
            "rule add lan --adapter kind:ethernet --gateway-mac 00:11:22:33:44:55 --fixed 02-AA-BB-CC-DD-EE --dry-run",
            "rule add rnd --adapter kind:physical --any --random --mode brand:apple --02 --dry-run",
            "schedule add nightly --adapter kind:wifi --on every:6h --dry-run",
            "agent install --dry-run",
            "agent uninstall --dry-run",
            "agent run --dry-run",
            "agent once --event logon --dry-run",
            "privacy hostname random --dry-run",
            "privacy hostname set TESTBOX1 --dry-run",
            "privacy ipv6 harden --dry-run",
            "privacy duid reset --dry-run",
            "hotspot unsync --dry-run",
        })
        {
            var (exit, text, error) = Cli((line + " --json").Split(' '));
            Assert.AreEqual(0, exit, line + "\n" + text + "\n" + error);
            StringAssert.Contains(text, "\"code\":\"dry_run\"");
        }
    }

    [TestMethod]
    public void RulesAreSavedListedChangedAndRemovedThroughTheCommandLine()
    {
        var folder = Path.Combine(Path.GetTempPath(), "openmac-cli-" + Guid.NewGuid().ToString("N"));
        var previous = AutomationStore.Folder;
        var enforce = SecureDirectory.Enforce;
        var elevated = CliContext.IsElevatedCheck;
        AutomationStore.Folder = folder;
        SecureDirectory.Enforce = false;
        CliContext.IsElevatedCheck = () => true;
        try
        {
            Assert.AreEqual(0, Cli("rule", "add", "home", "--adapter", "kind:wifi", "--ssid", "Home Net", "--stable", "--json").Exit);
            Assert.AreEqual(0, Cli("rule", "add", "lan", "--adapter", "kind:ethernet", "--any", "--fixed", "02-11-22-33-44-55", "--json").Exit);
            var twin = Cli("rule", "add", "twin", "--adapter", "kind:wifi", "--ssid", "Home Net", "--factory");
            Assert.AreEqual(2, twin.Exit, twin.Err);
            var same = Cli("rule", "add", "HOME", "--adapter", "kind:wifi", "--ssid", "Other", "--factory");
            Assert.AreEqual(2, same.Exit, same.Err);

            var list = Cli("rule", "list", "--json");
            StringAssert.Contains(list.Out, "\"name\":\"home\"");
            StringAssert.Contains(list.Out, "\"matchValue\":\"Home Net\"");
            StringAssert.Contains(list.Out, "\"mac\":\"02-11-22-33-44-55\"");

            Assert.AreEqual(0, Cli("rule", "disable", "home").Exit);
            Assert.IsFalse(AutomationStore.Load().Rules.First(r => r.Name == "home").Enabled);
            Assert.AreEqual(0, Cli("rule", "enable", "home").Exit);
            Assert.AreEqual(0, Cli("rule", "remove", "lan").Exit);
            Assert.AreEqual(1, AutomationStore.Load().Rules.Count);
            Assert.AreEqual(2, Cli("rule", "remove", "lan").Exit);

            Assert.AreEqual(0, Cli("schedule", "add", "nightly", "--adapter", "kind:physical", "--on", "every:6h", "--mode", "vendor").Exit);
            StringAssert.Contains(Cli("schedule", "list", "--json").Out, "\"on\":\"every:6h\"");
            Assert.AreEqual(0, Cli("schedule", "remove", "nightly").Exit);

            CliContext.IsElevatedCheck = () => false;
            Assert.AreEqual(5, Cli("rule", "add", "late", "--adapter", "kind:wifi", "--any", "--stable").Exit, "saving needs administrator rights");
            Assert.AreEqual(0, Cli("rule", "list").Exit, "reading does not");
        }
        finally
        {
            CliContext.IsElevatedCheck = elevated;
            AutomationStore.Folder = previous;
            SecureDirectory.Enforce = enforce;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [TestMethod]
    public void ChangingCommandsNeedExplicitConfirmation()
    {
        var elevated = CliContext.IsElevatedCheck;
        CliContext.IsElevatedCheck = () => true;
        try
        {
            foreach (var line in new[]
            {
                "agent install", "agent uninstall", "schedule run nightly", "privacy hostname random", "privacy hostname set TESTBOX1",
                "privacy hostname restore", "privacy duid reset", "privacy duid restore", "privacy ipv6 harden", "hotspot unsync",
            })
            {
                var (exit, text, error) = Cli(line.Split(' '));
                // Without --yes these either ask for it (2) or, for schedule run, report the schedule as unknown (2).
                Assert.AreEqual(2, exit, line + "\n" + text + "\n" + error);
            }
        }
        finally
        {
            CliContext.IsElevatedCheck = elevated;
        }
    }

    [TestMethod]
    public void HelpListsTheAutomationCommands()
    {
        foreach (var verb in new[] { "rule", "schedule", "agent", "privacy", "hotspot" })
        {
            var (exit, text, _) = Cli("help", verb, "--json");
            Assert.AreEqual(0, exit);
            StringAssert.Contains(text, "omac " + verb);
        }

        var all = Cli("help").Out;
        StringAssert.Contains(all, "Automation:");
        StringAssert.Contains(all, "agent install|uninstall --yes");
    }
}
