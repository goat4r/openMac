using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    internal static class TrayActions
    {
        internal static string RandomQuestion(DesktopAdapter adapter) =>
            $"Change {adapter.Name} to a new random address now? The connection will restart.";

        internal static AddressPlan Random(DesktopAdapter adapter, string oui, bool use02)
        {
            var random = MacAddress.GetNewMac(oui).ToString();
            var target = new MacAddress(TmacMacChange.ApplyFirstOctet02(random, use02 || adapter.Kind == AdapterKind.WiFi));
            return new AddressPlan(adapter, target, "random");
        }

        private static IEnumerable<AddressRule> Covering(DesktopAdapter adapter, IEnumerable<AddressRule> rules)
        {
            var observation = new AdapterObservation { Id = adapter.Id.ToString("B"), Kind = adapter.Kind };
            return rules.Where(rule => rule.Enabled && rule.Adapter.Matches(observation));
        }

        internal static string? RuleName(ChangeRecord record, IEnumerable<DesktopAdapter> adapters, IEnumerable<AddressRule> rules)
        {
            if (UndoPlanner.Find(record, adapters) is not { } adapter) return null;
            var candidates = Covering(adapter, rules).Where(rule => rule.Policy == RulePolicy.Stable ||
                rule.Policy == RulePolicy.Fixed && Equals(rule.FixedAddress, NetworkAdapter.ParseStoredAddress(record.Requested)))
                .Take(2).ToArray();
            return candidates.Length == 1 ? candidates[0].Name : null;
        }

        internal static string Tooltip(IEnumerable<DesktopAdapter> adapters, IEnumerable<AddressRule> rules)
        {
            var lines = adapters.Where(a => a.Current is { } current && !current.Equals(NetworkAdapter.UnknownMacAddress))
                .Select(a => $"{a.Name} {a.Address}" + (Covering(a, rules).Any() ? " (rule)" : ""));
            var text = string.Join("\r\n", lines);
            return Truncate(text.Length == 0 ? AppIdentity.AppTitle : text, 127);
        }

        // Run on the history worker. A console edit can briefly lock automation.json.
        internal static async Task<IReadOnlyList<AddressRule>> LoadRulesAsync(IReadOnlyList<AddressRule> previous)
        {
            for (var attempt = 1; ; attempt++)
            {
                try { return AutomationStore.Load().Rules; }
                catch (Exception ex)
                {
                    if (attempt == 3)
                    {
                        Diagnostics.Warning("tray_rules_unavailable", null, ("exception", ex.GetType().Name));
                        return previous;
                    }
                    await Task.Delay(250).ConfigureAwait(false);
                }
            }
        }

        internal static string Truncate(string text, int limit)
        {
            if (text.Length <= limit) return text;
            var length = limit - 1;
            if (char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length).TrimEnd() + "\u2026";
        }
    }
}
