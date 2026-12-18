using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Dzmac.Core.Automation
{
    internal enum DecisionKind
    {
        None,
        Apply,
        Restore,
    }

    /// <summary>What the rules say to do for one adapter right now, and why.</summary>
    internal sealed class RuleDecision
    {
        public DecisionKind Kind { get; set; }

        public AddressRule? Rule { get; set; }

        public MacAddress? Target { get; set; }

        public string Reason { get; set; } = string.Empty;

        /// <summary>Identifies this (rule, network, address) so a refusal is remembered for exactly that combination.</summary>
        public string? Key { get; set; }

        public static RuleDecision None(string reason, AddressRule? rule = null)
            => new RuleDecision { Kind = DecisionKind.None, Reason = reason, Rule = rule };
    }

    /// <summary>What the agent knows about one adapter between passes.</summary>
    internal sealed class AdapterState
    {
        public static readonly TimeSpan ReconnectAbsorbWindow = TimeSpan.FromMinutes(2);
        public const int RefuseAfterFailures = 3;
        public const int MaximumChangesPerWindow = 3;
        public static readonly TimeSpan ChangeWindow = TimeSpan.FromMinutes(10);

        public bool WasConnected { get; set; }

        public string? IdentityKey { get; set; }

        /// <summary>Counts connections: it rises when the adapter connects or moves to another network.</summary>
        public int Epoch { get; set; }

        /// <summary>The newest connection a random rule has already been applied to.</summary>
        public int HandledEpoch { get; set; }

        public int Failures { get; set; }

        public DateTime? BackoffUntilUtc { get; set; }

        public string? RefusedKey { get; set; }

        public DateTime? AbsorbUntilUtc { get; set; }

        public List<DateTime> ChangesUtc { get; } = new List<DateTime>();

        /// <summary>
        ///     Notes whether the adapter is connected and which network it is on, counting new connections.
        ///     <paramref name="sawDisconnect"/> says the adapter was seen down since the last look (a quick reconnect
        ///     between two passes, caught by the network-change snapshot).
        /// </summary>
        public void Observe(AdapterObservation observation, DateTime nowUtc, bool sawDisconnect = false)
        {
            if (observation.Connected)
            {
                var key = observation.Identity.Primary;
                if (!WasConnected || sawDisconnect)
                {
                    Epoch++;
                    if (AbsorbUntilUtc is { } until && nowUtc <= until)
                    {
                        // The adapter is coming back from a restart this agent started: not a new connection.
                        HandledEpoch = Epoch;
                    }
                }
                else if (IdentityKey != null && key != null && !string.Equals(IdentityKey, key, StringComparison.Ordinal))
                {
                    Epoch++;
                }

                if (key != null)
                {
                    IdentityKey = key;
                }
            }
            else
            {
                IdentityKey = null;
            }

            WasConnected = observation.Connected;
        }

        /// <summary>Called after the agent changed the adapter: the restart it caused must not count as a new connection.</summary>
        public void Absorb(AdapterObservation after, DateTime nowUtc)
        {
            WasConnected = after.Connected;
            IdentityKey = after.Identity.Primary ?? IdentityKey;
            HandledEpoch = Epoch;
            AbsorbUntilUtc = nowUtc + ReconnectAbsorbWindow;
        }

        public void RecordAttempt(RuleDecision decision, bool success, DateTime nowUtc)
        {
            ChangesUtc.Add(nowUtc);
            ChangesUtc.RemoveAll(time => nowUtc - time > ChangeWindow);
            if (success)
            {
                Failures = 0;
                BackoffUntilUtc = null;
                RefusedKey = null;
                return;
            }

            Failures++;
            BackoffUntilUtc = nowUtc + TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Failures)));
            if (Failures >= RefuseAfterFailures)
            {
                RefusedKey = decision.Key;
            }
        }
    }

    /// <summary>Derives the address a network always gets from this computer.</summary>
    internal static class StableAddress
    {
        /// <summary>
        ///     HMAC-SHA256 of the adapter and the network under the machine secret, cut to six bytes with the first octet
        ///     made locally administered and unicast (second hex digit 2, 6, A or E, which Wi-Fi drivers accept).
        /// </summary>
        public static MacAddress Derive(byte[] secret, string adapterId, string networkKey)
        {
            using var hmac = new HMACSHA256(secret);
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(adapterId.ToLowerInvariant() + "\n" + networkKey));
            var bytes = new byte[6];
            Array.Copy(hash, bytes, 6);
            bytes[0] = (byte)((bytes[0] & 0xFC) | 0x02);
            return new MacAddress(MacAddress.MacToString(bytes));
        }
    }

    /// <summary>
    ///     Decides, with no side effects on Windows, what to do for one adapter. The rules that name the network the
    ///     adapter is on win over "any network" rules; the first matching rule in the list wins among equals.
    /// </summary>
    internal static class RuleEngine
    {
        public static RuleDecision Decide(IReadOnlyList<AddressRule> rules, AdapterObservation adapter, AdapterState state, DateTime nowUtc,
            Func<byte[]?> secret, Func<AddressRule, MacAddress> randomAddress, bool sawDisconnect = false)
        {
            state.Observe(adapter, nowUtc, sawDisconnect);
            var covering = rules.Where(rule => rule.Enabled && rule.Adapter.Matches(adapter)).ToList();
            if (covering.Count == 0)
            {
                return RuleDecision.None("no rule covers this adapter");
            }

            var chosen = covering.FirstOrDefault(rule => rule.Match.IsSpecific && adapter.Connected && rule.Match.Matches(adapter.Identity))
                ?? covering.FirstOrDefault(rule => !rule.Match.IsSpecific);
            if (chosen is null)
            {
                return RuleDecision.None("no rule for the network it is on");
            }

            if (state.BackoffUntilUtc is { } until && until > nowUtc)
            {
                return RuleDecision.None($"waiting until {until.ToLocalTime():HH:mm} after a change that did not work", chosen);
            }

            var network = adapter.Identity.Primary;
            MacAddress? desired;
            switch (chosen.Policy)
            {
                case RulePolicy.Fixed:
                    desired = chosen.FixedAddress;
                    break;
                case RulePolicy.Stable:
                    if (network is null)
                    {
                        return RuleDecision.None("waiting to learn which network it is on", chosen);
                    }

                    var key = secret();
                    if (key is null)
                    {
                        return RuleDecision.None("no machine key yet (omac agent install creates it)", chosen);
                    }

                    desired = StableAddress.Derive(key, adapter.Id, network);
                    break;
                case RulePolicy.Factory:
                    desired = adapter.Factory;
                    if (desired is null)
                    {
                        return RuleDecision.None("the factory address is not known", chosen);
                    }

                    if (adapter.Live is { } liveFactory && liveFactory.Equals(desired))
                    {
                        return RuleDecision.None("already uses the factory address", chosen);
                    }

                    return Finish(DecisionKind.Restore, chosen, desired, network, state, nowUtc, "go back to the factory address");
                default:
                    if (!adapter.Connected)
                    {
                        return RuleDecision.None("not connected", chosen);
                    }

                    if (state.HandledEpoch == state.Epoch)
                    {
                        return RuleDecision.None("already randomized for this connection", chosen);
                    }

                    desired = randomAddress(chosen);
                    return Finish(DecisionKind.Apply, chosen, desired, network, state, nowUtc, "new connection: use a new random address");
            }

            if (desired is null)
            {
                return RuleDecision.None("the rule has no address", chosen);
            }

            if (adapter.Live is { } live && live.Equals(desired))
            {
                return RuleDecision.None("already uses " + desired.ToString(MacAddress.MacDelimiter.Dash), chosen);
            }

            return Finish(DecisionKind.Apply, chosen, desired, network, state, nowUtc,
                chosen.Policy == RulePolicy.Stable ? "use this network's stable address" : "use the fixed address");
        }

        private static RuleDecision Finish(DecisionKind kind, AddressRule rule, MacAddress desired, string? network, AdapterState state, DateTime nowUtc, string reason)
        {
            // A random address differs every time, so a refusal is remembered for the rule and network only.
            var key = rule.Policy == RulePolicy.Random
                ? rule.Name + "|" + network
                : rule.Name + "|" + network + "|" + desired.ToString();
            if (state.RefusedKey != null && string.Equals(state.RefusedKey, key, StringComparison.Ordinal))
            {
                return RuleDecision.None("the adapter refused this earlier; not trying again until the network or rule changes", rule);
            }

            state.ChangesUtc.RemoveAll(time => nowUtc - time > AdapterState.ChangeWindow);
            if (state.ChangesUtc.Count >= AdapterState.MaximumChangesPerWindow)
            {
                return RuleDecision.None($"paused: {AdapterState.MaximumChangesPerWindow} changes in {(int)AdapterState.ChangeWindow.TotalMinutes} minutes", rule);
            }

            return new RuleDecision { Kind = kind, Rule = rule, Target = desired, Reason = reason, Key = key };
        }

        /// <summary>What the rules would do for this adapter on a first look (a new connection), without remembering anything.</summary>
        public static RuleDecision Plan(IReadOnlyList<AddressRule> rules, AdapterObservation adapter, DateTime nowUtc,
            Func<byte[]?> secret, Func<AddressRule, MacAddress> randomAddress)
            => Decide(rules, adapter, new AdapterState(), nowUtc, secret, randomAddress);
    }

    internal enum AgentEvent
    {
        Tick,
        Boot,
        Logon,
    }

    /// <summary>Decides which scheduled randomizations are due.</summary>
    internal static class ScheduleEngine
    {
        public static IReadOnlyList<ScheduleEntry> Due(IReadOnlyList<ScheduleEntry> entries, AgentEvent evt, DateTime nowUtc,
            IReadOnlyDictionary<string, DateTime> lastRunUtc)
        {
            var due = new List<ScheduleEntry>();
            foreach (var entry in entries.Where(e => e.Enabled))
            {
                switch (entry.On.Kind)
                {
                    case TriggerKind.Boot:
                        if (evt == AgentEvent.Boot)
                        {
                            due.Add(entry);
                        }

                        break;
                    case TriggerKind.Logon:
                        if (evt == AgentEvent.Logon)
                        {
                            due.Add(entry);
                        }

                        break;
                    default:
                        var last = lastRunUtc.TryGetValue(entry.Name, out var ran) ? ran : entry.CreatedUtc;
                        if (nowUtc - last >= entry.On.Interval)
                        {
                            due.Add(entry);
                        }

                        break;
                }
            }

            return due;
        }
    }
}
