using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Dzmac.Core.Automation
{
    /// <summary>What a rule does with the adapter's address while it is on a matching network.</summary>
    internal enum RulePolicy
    {
        /// <summary>A fixed address you choose.</summary>
        Fixed,

        /// <summary>A private address that is the same every time on the same network and different on every other network.</summary>
        Stable,

        /// <summary>A new random address each time the adapter connects.</summary>
        Random,

        /// <summary>The factory address.</summary>
        Factory,
    }

    /// <summary>How a rule recognizes a network.</summary>
    internal enum MatchKind
    {
        Any,
        Ssid,
        GatewayMac,
    }

    internal enum TriggerKind
    {
        Boot,
        Logon,
        Every,
    }

    /// <summary>What an adapter is connected to: the Wi-Fi network name and/or the router's hardware address.</summary>
    internal sealed class NetworkIdentity
    {
        public static readonly NetworkIdentity None = new NetworkIdentity(null, null);

        public NetworkIdentity(string? ssid, string? gatewayMac)
        {
            Ssid = string.IsNullOrEmpty(ssid) ? null : ssid;
            GatewayMac = string.IsNullOrEmpty(gatewayMac) ? null : gatewayMac!.ToUpperInvariant();
        }

        public string? Ssid { get; }

        /// <summary>The default gateway's hardware address, dashed and upper case.</summary>
        public string? GatewayMac { get; }

        /// <summary>The key that names this network: the SSID for Wi-Fi, otherwise the router's address; null while unknown.</summary>
        public string? Primary => Ssid != null ? "ssid:" + Ssid : GatewayMac != null ? "gw:" + GatewayMac : null;

        public override string ToString() => Primary ?? "(unknown network)";
    }

    /// <summary>The rule's network condition.</summary>
    internal sealed class NetworkMatch
    {
        public static readonly NetworkMatch Any = new NetworkMatch(MatchKind.Any, string.Empty);

        public NetworkMatch(MatchKind kind, string value)
        {
            Kind = kind;
            Value = value;
        }

        public MatchKind Kind { get; }

        public string Value { get; }

        public bool IsSpecific => Kind != MatchKind.Any;

        public bool Matches(NetworkIdentity identity) => Kind switch
        {
            MatchKind.Any => true,
            MatchKind.Ssid => identity.Ssid != null && string.Equals(identity.Ssid, Value, StringComparison.Ordinal),
            MatchKind.GatewayMac => identity.GatewayMac != null && string.Equals(identity.GatewayMac, Value, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

        public override string ToString() => Kind switch
        {
            MatchKind.Ssid => "Wi-Fi network \"" + Value + "\"",
            MatchKind.GatewayMac => "router or DHCP server " + Value,
            _ => "any network",
        };
    }

    /// <summary>Which adapters a rule or schedule applies to: a kind (<c>kind:wifi</c>) or one adapter's GUID.</summary>
    internal sealed class AdapterSpec
    {
        private static readonly string[] Kinds = { "wifi", "ethernet", "physical" };

        private AdapterSpec(string text, string? kind, Guid? id)
        {
            Text = text;
            Kind = kind;
            Id = id;
        }

        /// <summary>The text stored in the configuration: <c>kind:wifi</c>, <c>kind:ethernet</c>, <c>kind:physical</c> or <c>{GUID}</c>.</summary>
        public string Text { get; }

        public string? Kind { get; }

        public Guid? Id { get; }

        public static AdapterSpec Parse(string? text)
        {
            var value = (text ?? string.Empty).Trim();
            if (value.StartsWith("kind:", StringComparison.OrdinalIgnoreCase))
            {
                var kind = value.Substring(5).Trim().ToLowerInvariant();
                if (!Kinds.Contains(kind))
                {
                    throw new FormatException($"Unknown adapter kind '{kind}'. Use kind:wifi, kind:ethernet or kind:physical.");
                }

                return new AdapterSpec("kind:" + kind, kind, null);
            }

            if (Guid.TryParse(value, out var id))
            {
                return new AdapterSpec(id.ToString("B").ToUpperInvariant(), null, id);
            }

            throw new FormatException("An adapter is kind:wifi, kind:ethernet, kind:physical or a connection GUID (as shown by 'omac show').");
        }

        public bool Matches(AdapterObservation adapter)
        {
            if (Id is { } id)
            {
                return Guid.TryParse(adapter.Id, out var own) && own == id;
            }

            return Kind switch
            {
                "wifi" => adapter.Kind == AdapterKind.WiFi,
                "ethernet" => adapter.Kind == AdapterKind.Ethernet,
                "physical" => adapter.Kind == AdapterKind.WiFi || adapter.Kind == AdapterKind.Ethernet,
                _ => false,
            };
        }

        public override string ToString() => Text;
    }

    /// <summary>An adapter as the agent sees it on one pass: cheap to read, no registry or WMI work.</summary>
    internal sealed class AdapterObservation
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public AdapterKind Kind { get; set; } = AdapterKind.Other;

        public bool Connected { get; set; }

        public NetworkIdentity Identity { get; set; } = NetworkIdentity.None;

        public MacAddress? Live { get; set; }

        public MacAddress? Factory { get; set; }
    }

    /// <summary>One per-network address rule.</summary>
    internal sealed class AddressRule
    {
        public string Name { get; set; } = string.Empty;

        public bool Enabled { get; set; } = true;

        public AdapterSpec Adapter { get; set; } = AdapterSpec.Parse("kind:physical");

        /// <summary>Display name of the adapter when the rule was made (the GUID is what matches).</summary>
        public string? AdapterLabel { get; set; }

        public NetworkMatch Match { get; set; } = NetworkMatch.Any;

        public RulePolicy Policy { get; set; } = RulePolicy.Stable;

        /// <summary>The address of a <see cref="RulePolicy.Fixed"/> rule.</summary>
        public MacAddress? FixedAddress { get; set; }

        /// <summary>How a <see cref="RulePolicy.Random"/> address is made (laa, vendor, keep-vendor, brand:name).</summary>
        public string Mode { get; set; } = "laa";

        public bool Force02 { get; set; }

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        public string Describe()
            => $"{Name}: {(Enabled ? "on" : "off")}, {Adapter.Text}{(AdapterLabel is null ? string.Empty : " (" + AdapterLabel + ")")}, {Match}, "
               + Policy switch
               {
                   RulePolicy.Fixed => "fixed " + FixedAddress?.ToString(MacAddress.MacDelimiter.Dash),
                   RulePolicy.Stable => "stable address for each network",
                   RulePolicy.Random => "new random address (" + Mode + ") each connection",
                   _ => "factory address",
               };
    }

    /// <summary>When a scheduled randomization runs.</summary>
    internal sealed class ScheduleTrigger
    {
        public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(15);
        public static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(365);

        public ScheduleTrigger(TriggerKind kind, TimeSpan interval)
        {
            Kind = kind;
            Interval = interval;
        }

        public TriggerKind Kind { get; }

        public TimeSpan Interval { get; }

        /// <summary>Accepts <c>boot</c>, <c>logon</c> and <c>every:90m</c>, <c>every:6h</c>, <c>every:2d</c>.</summary>
        public static ScheduleTrigger Parse(string? text)
        {
            var value = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (value == "boot")
            {
                return new ScheduleTrigger(TriggerKind.Boot, TimeSpan.Zero);
            }

            if (value == "logon")
            {
                return new ScheduleTrigger(TriggerKind.Logon, TimeSpan.Zero);
            }

            var match = Regex.Match(value, @"^every:(\d{1,5})([mhd])$", RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                throw new FormatException("A trigger is boot, logon or every:<n>m|h|d, for example every:6h.");
            }

            var amount = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var interval = match.Groups[2].Value switch
            {
                "m" => TimeSpan.FromMinutes(amount),
                "h" => TimeSpan.FromHours(amount),
                _ => TimeSpan.FromDays(amount),
            };
            if (interval < MinimumInterval || interval > MaximumInterval)
            {
                throw new FormatException("A repeating change must be between every:15m and every:365d. Changing the address more often keeps dropping the connection.");
            }

            return new ScheduleTrigger(TriggerKind.Every, interval);
        }

        public override string ToString()
        {
            if (Kind == TriggerKind.Boot)
            {
                return "boot";
            }

            if (Kind == TriggerKind.Logon)
            {
                return "logon";
            }

            return Interval.TotalDays >= 1 && Interval.TotalDays == Math.Floor(Interval.TotalDays) ? $"every:{(int)Interval.TotalDays}d"
                : Interval.TotalHours >= 1 && Interval.TotalHours == Math.Floor(Interval.TotalHours) ? $"every:{(int)Interval.TotalHours}h"
                : $"every:{(int)Interval.TotalMinutes}m";
        }
    }

    /// <summary>One scheduled randomization.</summary>
    internal sealed class ScheduleEntry
    {
        public string Name { get; set; } = string.Empty;

        public bool Enabled { get; set; } = true;

        public AdapterSpec Adapter { get; set; } = AdapterSpec.Parse("kind:physical");

        public string? AdapterLabel { get; set; }

        public ScheduleTrigger On { get; set; } = new ScheduleTrigger(TriggerKind.Boot, TimeSpan.Zero);

        public string Mode { get; set; } = "laa";

        public bool Force02 { get; set; }

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        public string Describe()
            => $"{Name}: {(Enabled ? "on" : "off")}, {Adapter.Text}{(AdapterLabel is null ? string.Empty : " (" + AdapterLabel + ")")}, {On}, random address ({Mode})";
    }

    internal sealed class AgentSettings
    {
        public int IntervalSeconds { get; set; } = 30;

        /// <summary>How long the agent watches the connection after a change before undoing it (0 = do not check).</summary>
        public int RollbackSeconds { get; set; } = 15;
    }

    /// <summary>Everything the agent is told to do, stored in %ProgramData%\OpenMAC\automation.json.</summary>
    internal sealed class AutomationConfig
    {
        public const int CurrentVersion = 1;
        public const int MaximumRules = 100;
        public const int MaximumSchedules = 50;
        public const int MaximumBytes = 512 * 1024;
        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 _.\-]{0,39}$", RegexOptions.CultureInvariant);

        public int Version { get; set; } = CurrentVersion;

        public AgentSettings Agent { get; } = new AgentSettings();

        public List<AddressRule> Rules { get; } = new List<AddressRule>();

        public List<ScheduleEntry> Schedules { get; } = new List<ScheduleEntry>();

        public static string CheckName(string? name, string what)
        {
            var value = (name ?? string.Empty).Trim();
            if (!NamePattern.IsMatch(value))
            {
                throw new FormatException($"A {what} name is 1 to 40 letters, digits, spaces, dots, dashes or underscores, starting with a letter or digit.");
            }

            return value;
        }

        public static string CheckSsid(string? ssid)
        {
            var value = ssid ?? string.Empty;
            if (value.Length == 0 || Encoding.UTF8.GetByteCount(value) > 32 || value.Any(char.IsControl))
            {
                throw new FormatException("A Wi-Fi network name is 1 to 32 bytes without control characters.");
            }

            return value;
        }

        /// <summary>Checks the whole configuration; throws <see cref="FormatException"/> with a sentence that names the problem.</summary>
        public void Validate()
        {
            if (Rules.Count > MaximumRules || Schedules.Count > MaximumSchedules)
            {
                throw new FormatException($"At most {MaximumRules} rules and {MaximumSchedules} schedules are supported.");
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in Rules)
            {
                CheckName(rule.Name, "rule");
                if (!names.Add("rule:" + rule.Name))
                {
                    throw new FormatException($"There are two rules named '{rule.Name}'.");
                }

                if (rule.Policy == RulePolicy.Fixed && rule.FixedAddress is null)
                {
                    throw new FormatException($"Rule '{rule.Name}' is fixed but has no address.");
                }

                if (rule.Policy == RulePolicy.Fixed && rule.FixedAddress is { } fixedAddress
                    && (Convert.ToByte(fixedAddress.ToString().Substring(0, 2), 16) & 0x01) != 0)
                {
                    throw new FormatException($"Rule '{rule.Name}': a multicast address (odd first octet) cannot be an adapter's address.");
                }

                if (rule.Policy == RulePolicy.Random && !MacGenerator.TryParseMode(rule.Mode, out _, out _))
                {
                    throw new FormatException($"Rule '{rule.Name}' has an unknown random mode '{rule.Mode}'.");
                }

                if (rule.Match.Kind == MatchKind.Ssid)
                {
                    CheckSsid(rule.Match.Value);
                }

                if (rule.Match.Kind == MatchKind.GatewayMac && !MacAddress.IsValidMac(rule.Match.Value.Replace("-", string.Empty)))
                {
                    throw new FormatException($"Rule '{rule.Name}' has an invalid router address.");
                }
            }

            foreach (var schedule in Schedules)
            {
                CheckName(schedule.Name, "schedule");
                if (!names.Add("schedule:" + schedule.Name))
                {
                    throw new FormatException($"There are two schedules named '{schedule.Name}'.");
                }

                if (!MacGenerator.TryParseMode(schedule.Mode, out _, out _))
                {
                    throw new FormatException($"Schedule '{schedule.Name}' has an unknown random mode '{schedule.Mode}'.");
                }
            }

            if (Agent.IntervalSeconds < 5 || Agent.IntervalSeconds > 3600 || Agent.RollbackSeconds < 0 || Agent.RollbackSeconds > 120)
            {
                throw new FormatException("The agent interval is 5 to 3600 seconds and the connection check 0 to 120 seconds.");
            }
        }

        public string ToJson()
        {
            var root = new Dictionary<string, object?>
            {
                ["version"] = Version,
                ["agent"] = new Dictionary<string, object?>
                {
                    ["intervalSeconds"] = Agent.IntervalSeconds,
                    ["rollbackSeconds"] = Agent.RollbackSeconds,
                },
                ["rules"] = Rules.Select(rule => (object)new Dictionary<string, object?>
                {
                    ["name"] = rule.Name,
                    ["enabled"] = rule.Enabled,
                    ["adapter"] = rule.Adapter.Text,
                    ["adapterLabel"] = rule.AdapterLabel,
                    ["match"] = new Dictionary<string, object?>
                    {
                        ["kind"] = rule.Match.Kind switch { MatchKind.Ssid => "ssid", MatchKind.GatewayMac => "gateway-mac", _ => "any" },
                        ["value"] = rule.Match.Value,
                    },
                    ["policy"] = rule.Policy.ToString().ToLowerInvariant(),
                    ["mac"] = rule.FixedAddress?.ToString(MacAddress.MacDelimiter.Dash),
                    ["mode"] = rule.Mode,
                    ["force02"] = rule.Force02,
                    ["created"] = rule.CreatedUtc.ToString("o", CultureInfo.InvariantCulture),
                }).ToList(),
                ["schedules"] = Schedules.Select(schedule => (object)new Dictionary<string, object?>
                {
                    ["name"] = schedule.Name,
                    ["enabled"] = schedule.Enabled,
                    ["adapter"] = schedule.Adapter.Text,
                    ["adapterLabel"] = schedule.AdapterLabel,
                    ["on"] = schedule.On.ToString(),
                    ["mode"] = schedule.Mode,
                    ["force02"] = schedule.Force02,
                    ["created"] = schedule.CreatedUtc.ToString("o", CultureInfo.InvariantCulture),
                }).ToList(),
            };
            return new JavaScriptSerializer().Serialize(root);
        }

        /// <summary>Reads and validates a configuration; throws <see cref="InvalidDataException"/> with a readable reason.</summary>
        public static AutomationConfig FromJson(string json)
        {
            if (Encoding.UTF8.GetByteCount(json) > MaximumBytes)
            {
                throw new InvalidDataException("The automation file is too large.");
            }

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaximumBytes, RecursionLimit = 8 };
                if (!(serializer.DeserializeObject(json) is IDictionary<string, object> root))
                {
                    throw new InvalidDataException("The automation file is not a JSON object.");
                }

                var config = new AutomationConfig();
                config.Version = Int(root, "version") ?? CurrentVersion;
                if (config.Version < 1 || config.Version > CurrentVersion)
                {
                    throw new InvalidDataException($"The automation file is version {config.Version}; this OpenMAC reads version {CurrentVersion}. Update OpenMAC.");
                }

                if (root.TryGetValue("agent", out var agentValue) && agentValue is IDictionary<string, object> agent)
                {
                    config.Agent.IntervalSeconds = Int(agent, "intervalSeconds") ?? config.Agent.IntervalSeconds;
                    config.Agent.RollbackSeconds = Int(agent, "rollbackSeconds") ?? config.Agent.RollbackSeconds;
                }

                foreach (var item in List(root, "rules"))
                {
                    var match = item.TryGetValue("match", out var matchValue) && matchValue is IDictionary<string, object> m ? m : new Dictionary<string, object>();
                    var kindText = Text(match, "kind") ?? "any";
                    var kind = kindText switch
                    {
                        "ssid" => MatchKind.Ssid,
                        "gateway-mac" => MatchKind.GatewayMac,
                        "any" => MatchKind.Any,
                        _ => throw new InvalidDataException($"Unknown network match '{kindText}'."),
                    };
                    var policyText = Text(item, "policy") ?? string.Empty;
                    if (!Enum.TryParse<RulePolicy>(policyText, true, out var policy))
                    {
                        throw new InvalidDataException($"Unknown rule policy '{policyText}'.");
                    }

                    var mac = Text(item, "mac");
                    config.Rules.Add(new AddressRule
                    {
                        Name = Text(item, "name") ?? string.Empty,
                        Enabled = Bool(item, "enabled") ?? true,
                        Adapter = AdapterSpec.Parse(Text(item, "adapter")),
                        AdapterLabel = Text(item, "adapterLabel"),
                        Match = new NetworkMatch(kind, Text(match, "value") ?? string.Empty),
                        Policy = policy,
                        FixedAddress = string.IsNullOrEmpty(mac) ? null : new MacAddress(mac!.Replace("-", string.Empty).Replace(":", string.Empty)),
                        Mode = Text(item, "mode") ?? "laa",
                        Force02 = Bool(item, "force02") ?? false,
                        CreatedUtc = Date(item, "created"),
                    });
                }

                foreach (var item in List(root, "schedules"))
                {
                    config.Schedules.Add(new ScheduleEntry
                    {
                        Name = Text(item, "name") ?? string.Empty,
                        Enabled = Bool(item, "enabled") ?? true,
                        Adapter = AdapterSpec.Parse(Text(item, "adapter")),
                        AdapterLabel = Text(item, "adapterLabel"),
                        On = ScheduleTrigger.Parse(Text(item, "on")),
                        Mode = Text(item, "mode") ?? "laa",
                        Force02 = Bool(item, "force02") ?? false,
                        CreatedUtc = Date(item, "created"),
                    });
                }

                config.Validate();
                return config;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is InvalidCastException)
            {
                throw new InvalidDataException("The automation file is not valid: " + ex.Message, ex);
            }
        }

        private static IEnumerable<IDictionary<string, object>> List(IDictionary<string, object> source, string key)
        {
            if (!source.TryGetValue(key, out var value) || value is null)
            {
                return Enumerable.Empty<IDictionary<string, object>>();
            }

            if (!(value is System.Collections.IEnumerable items) || value is string)
            {
                throw new InvalidDataException($"'{key}' must be a list.");
            }

            return items.Cast<object>().Select(item => item as IDictionary<string, object>
                ?? throw new InvalidDataException($"'{key}' must contain objects.")).ToList();
        }

        private static string? Text(IDictionary<string, object> source, string key)
            => source.TryGetValue(key, out var value) ? value as string : null;

        private static bool? Bool(IDictionary<string, object> source, string key)
            => source.TryGetValue(key, out var value) && value is bool flag ? flag : (bool?)null;

        private static int? Int(IDictionary<string, object> source, string key)
            => source.TryGetValue(key, out var value) && value is int number ? number : (int?)null;

        private static DateTime Date(IDictionary<string, object> source, string key)
            => DateTime.TryParse(Text(source, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                ? date : DateTime.UtcNow;
    }
}
