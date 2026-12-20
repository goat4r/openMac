using System;
using System.Collections.Generic;
using System.Linq;

namespace Dzmac.Core.Automation
{
    internal sealed class AutomationSummary
    {
        private readonly AutomationConfig _config;
        private readonly AgentStateFile _state;
        private readonly PauseStatus _pause;
        private readonly DateTime _nowUtc;
        private readonly IReadOnlyList<ScheduleEntry> _due;

        internal AutomationSummary(AutomationConfig config, AgentStateFile state, PauseStatus pause, DateTime nowUtc)
        {
            _config = config;
            _state = state;
            _pause = pause;
            _nowUtc = nowUtc;
            _due = ScheduleEngine.Due(config.Schedules, AgentEvent.Tick, nowUtc, state.ScheduleLastRunUtc);
        }

        internal static AutomationSummary? Read()
        {
            try
            {
                var config = AutomationStore.Load();
                if (config.Rules.Count == 0 && config.Schedules.Count == 0) return null;
                return new AutomationSummary(config, AutomationStore.LoadState(), AutomationPause.GetStatus(), DateTime.UtcNow);
            }
            catch (Exception)
            {
                // Invalid or inaccessible automation files must not prevent adapter discovery.
                return null;
            }
        }

        internal bool NeedsSsid => _config.Rules.Any(r => r.Enabled && r.Match.Kind == MatchKind.Ssid);
        internal bool NeedsGateway => _config.Rules.Any(r => r.Enabled && r.Match.Kind == MatchKind.GatewayMac);

        internal (string Text, string Tip) Describe(AdapterObservation adapter, MacAddress? configured)
        {
            // Only the winning rule matters. Planning never needs a real key or a new random address here.
            var rule = RuleEngine.Plan(_config.Rules, adapter, _nowUtc, () => null,
                _ => adapter.Live ?? NetworkAdapter.UnknownMacAddress).Rule;
            var parts = new List<string>();
            var details = new List<string>();
            if (rule != null)
            {
                var policy = rule.Policy switch
                {
                    RulePolicy.Fixed => "fixed",
                    RulePolicy.Factory => "factory",
                    RulePolicy.Stable => "stable",
                    _ => "new address each connection"
                };
                parts.Add(rule.Policy == RulePolicy.Random ? policy : rule.Name + " · " + policy);
                details.Add(rule.Name + " · " + policy);
            }

            // The agent skips schedules even if a covering rule targets a different network.
            var covered = _config.Rules.Any(r => r.Enabled && r.Adapter.Matches(adapter));
            var schedules = _config.Schedules.Where(s => s.Enabled && s.Adapter.Matches(adapter))
                .OrderBy(s => s.On.Kind == TriggerKind.Every ? NextUtc(s) : DateTime.MaxValue).ToList();
            foreach (var entry in schedules)
            {
                var schedule = Frequency(entry.On);
                if (covered) schedule += " · skipped";
                else if (!_pause.IsPaused && entry.On.Kind == TriggerKind.Every)
                    schedule += _due.Contains(entry) ? " · due now" : " · next " + Next(entry);
                parts.Add(schedule);
                details.Add(entry.Name + " · " + schedule);
            }

            if (covered && schedules.Count > 0)
                details.Add("Schedules skip this adapter because an enabled rule covers it.");
            if (parts.Count > 0 && _pause.IsPaused)
            {
                parts.Insert(0, "Paused");
                details.Insert(0, _pause.Description);
            }

            var text = string.Join(" | ", parts);
            if (configured is not null && adapter.Live is { } live && !live.Equals(NetworkAdapter.UnknownMacAddress)
                && !live.Equals(configured))
            {
                text = text.Length == 0 ? "!" : "! " + text;
                details.Insert(0, "The driver is still using " + live.ToString(MacAddress.MacDelimiter.Dash)
                    + " instead of the configured address " + configured.ToString(MacAddress.MacDelimiter.Dash) + ".");
            }
            return (text, string.Join(Environment.NewLine, details));
        }

        private static string Frequency(ScheduleTrigger trigger)
        {
            if (trigger.Kind == TriggerKind.Boot) return "at startup";
            if (trigger.Kind == TriggerKind.Logon) return "at sign-in";
            var interval = trigger.Interval;
            if (interval.Ticks % TimeSpan.TicksPerDay == 0) return $"every {interval.Days} d";
            if (interval.Ticks % TimeSpan.TicksPerHour == 0) return $"every {interval.TotalHours} h";
            return $"every {interval.TotalMinutes} min";
        }

        private DateTime NextUtc(ScheduleEntry entry)
        {
            var last = _state.ScheduleLastRunUtc.TryGetValue(entry.Name, out var ran) ? ran : entry.CreatedUtc;
            return last + entry.On.Interval;
        }

        private string Next(ScheduleEntry entry)
        {
            var local = NextUtc(entry).ToLocalTime();
            return local.ToString(local.Date == _nowUtc.ToLocalTime().Date ? "HH:mm" : "MMM d HH:mm");
        }
    }
}
