using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    /// <summary>Maps desktop selections to the same rule and schedule models used by the console.</summary>
    internal static class AutomationEditor
    {
        internal static NetworkMatch? CurrentNetwork(AdapterObservation? adapter)
        {
            if (adapter?.Connected != true) return null;
            if (adapter.Identity.Ssid is { } name)
                return new NetworkMatch(MatchKind.Ssid, AutomationConfig.CheckSsid(name));
            return adapter.Identity.GatewayMac is { } router ? Router(router) : null;
        }

        internal static NetworkMatch Router(string value)
            => new NetworkMatch(MatchKind.GatewayMac, Address(value).ToString(MacAddress.MacDelimiter.Dash));

        internal static MacAddress Address(string value)
        {
            var hex = value.Trim().Replace("-", "").Replace(":", "").ToUpperInvariant();
            if (!MacAddress.IsValidMac(hex))
                throw new FormatException("Enter six pairs of hexadecimal digits, for example 02-11-22-33-44-55.");
            if (hex == "000000000000" || (Convert.ToByte(hex.Substring(0, 2), 16) & 1) != 0)
                throw new FormatException("Enter a unicast address. An all-zero or multicast address cannot identify an adapter.");
            return new MacAddress(hex);
        }

        internal static string AdapterName(AdapterSpec spec, string? label) => spec.Kind switch
        {
            "wifi" => "All Wi-Fi adapters",
            "ethernet" => "All Ethernet adapters",
            "physical" => "All physical adapters",
            _ => label ?? spec.Text
        };

        internal static string NetworkName(NetworkMatch match) => match.Kind switch
        {
            MatchKind.Ssid => "Wi-Fi \"" + match.Value + "\"",
            MatchKind.GatewayMac => "Router " + match.Value,
            _ => "Any other network"
        };

        internal static string Style(string mode, bool force02 = false)
        {
            MacGenerator.TryParseMode(mode, out var kind, out var brand);
            var text = kind switch
            {
                RandomMacMode.KeepVendor => "Same vendor",
                RandomMacMode.Vendor => "Random vendor",
                RandomMacMode.Brand => "Brand - " + (brand?.ToLowerInvariant() switch
                {
                    "hp" => "HP",
                    "tp-link" => "TP-Link",
                    "asus" => "ASUS",
                    _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(brand ?? "")
                }),
                _ => "Private"
            };
            return text + (force02 ? " (02)" : "");
        }

        internal static string RuleAddress(AddressRule rule) => rule.Policy switch
        {
            RulePolicy.Fixed => rule.FixedAddress!.ToString(MacAddress.MacDelimiter.Dash),
            RulePolicy.Factory => "Factory address",
            RulePolicy.Random => "Random - " + Style(rule.Mode, rule.Force02),
            _ => "Stable per network"
        };

        internal static string Frequency(ScheduleTrigger trigger)
        {
            if (trigger.Kind == TriggerKind.Boot) return "At startup";
            if (trigger.Kind == TriggerKind.Logon) return "At sign-in";
            var interval = trigger.ToString().Substring("every:".Length);
            var unit = interval[interval.Length - 1] switch { 'm' => "minute", 'h' => "hour", _ => "day" };
            var number = interval.Substring(0, interval.Length - 1);
            return "Every " + (number == "1" ? unit : number + " " + unit + "s");
        }

        internal static string Time(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        // ScheduleEngine uses the last pass, or the creation time for an interval that has never fired.
        internal static string Next(ScheduleEntry schedule, DateTime? lastRun, DateTime now)
        {
            if (!schedule.Enabled) return "Off";
            if (schedule.On.Kind != TriggerKind.Every) return Frequency(schedule.On);
            var next = (lastRun ?? schedule.CreatedUtc).Add(schedule.On.Interval);
            return next <= now ? "Due" : Time(next);
        }

        internal static void SaveRule(AutomationConfig config, int index, AddressRule rule)
        {
            var twin = config.Rules.Where((_, i) => i != index).FirstOrDefault(other =>
                other.Adapter.Text == rule.Adapter.Text && other.Match.Kind == rule.Match.Kind &&
                other.Match.Value == rule.Match.Value);
            if (twin != null) throw new FormatException($"The rule '{twin.Name}' already covers this adapter and network.");
            if (index < 0) config.Rules.Add(rule);
            else config.Rules[index] = rule;
        }

        internal static void SaveSchedule(AutomationConfig config, int index, ScheduleEntry entry)
        {
            if (index < 0) config.Schedules.Add(entry);
            else config.Schedules[index] = entry;
        }

        // The list indices in a modal editor only refer to the snapshot the user actually saw.
        internal static void RequireCurrent(AutomationConfig displayed, AutomationConfig current)
        {
            if (!string.Equals(displayed.ToJson(), current.ToJson(), StringComparison.Ordinal))
                throw new InvalidOperationException("The automation settings changed in another window. Refresh and try again.");
        }

        internal static string Preview(string id)
        {
            var host = new WindowsAgentHost();
            var adapter = host.Observe().FirstOrDefault(n => n.Live is not null && string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("The adapter is no longer available. Refresh and select another adapter.");
            // Only read an existing key. A test must never create one or start an agent pass.
            var decision = RuleEngine.Plan(AutomationStore.Load().Rules, adapter, host.UtcNow,
                AutomationStore.TryReadSecret, rule => host.RandomAddress(adapter, rule.Mode, rule.Force02));
            var network = CurrentNetwork(adapter);
            var result = decision.Kind switch
            {
                DecisionKind.Apply => "Use " + decision.Target?.ToString(MacAddress.MacDelimiter.Dash),
                DecisionKind.Restore => "Restore the factory address",
                _ => "Leave the address unchanged"
            };
            return string.Join("\r\n", new[]
            {
                adapter.Name + "   " + (network == null ? (adapter.Connected ? "Unknown network" : "Disconnected") : NetworkName(network)),
                "Current address   " + adapter.Live?.ToString(MacAddress.MacDelimiter.Dash),
                "Matching rule   " + (decision.Rule?.Name ?? "None"),
                "", result, decision.Reason, "",
                decision.Rule?.Policy == RulePolicy.Random ? "This random address is an example. No changes were made." : "No changes were made."
            });
        }

        internal static void InstallAgent()
        {
            var program = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "omac.exe");
            if (AgentTasks.CheckProgram(program) is { } problem) throw new InvalidOperationException(problem);
            AutomationStore.Load();
            SecureDirectory.Ensure(AutomationStore.Folder);
            AutomationStore.GetOrCreateSecret();
            AgentTasks.Install(program);
        }
    }
}
