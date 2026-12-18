using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Dzmac.Core.Automation
{
    /// <summary>Everything the agent needs from Windows and from disk, so the logic can be tested with fakes.</summary>
    internal interface IAgentHost
    {
        DateTime UtcNow { get; }

        string BootId { get; }

        PauseStatus Pause { get; }

        IReadOnlyList<AdapterObservation> Observe();

        /// <summary>The adapter again after a change, waiting up to <paramref name="timeout"/> for it to reconnect.</summary>
        AdapterObservation? WaitForReconnect(string adapterId, TimeSpan timeout);

        MacOperationResult Change(AdapterObservation adapter, MacAddress target, string source, string action, int rollbackSeconds);

        MacOperationResult Restore(AdapterObservation adapter, string source);

        MacAddress RandomAddress(AdapterObservation adapter, string mode, bool force02);

        bool HotspotActive();

        AutomationConfig LoadConfig();

        DateTime ConfigStamp { get; }

        byte[]? Secret();

        AgentStateFile LoadState();

        void SaveState(AgentStateFile state);

        void Log(string level, string message);

        /// <summary>Takes the right to run a pass (the resident agent and one-off runs must not overlap); null when another pass keeps it.</summary>
        IDisposable? EnterPass();

        /// <summary>The adapters that are up right now; a cheap read for the network-change snapshot.</summary>
        ISet<string> ConnectedIds();
    }

    /// <summary>What one pass of the agent did.</summary>
    internal sealed class TickReport
    {
        public List<string> Messages { get; } = new List<string>();

        public int Changes { get; set; }

        public int Failures { get; set; }

        public bool Paused { get; set; }
    }

    /// <summary>
    ///     The background agent's brain: on each pass it runs the schedules that are due, then lets the rules decide
    ///     what each adapter should use on the network it is on. A change that loses the connection is undone, and an
    ///     adapter that refuses an address is left alone instead of being asked again and again.
    /// </summary>
    internal sealed class AgentRunner
    {
        private readonly IAgentHost _host;
        private readonly Dictionary<string, AdapterState> _states = new Dictionary<string, AdapterState>(StringComparer.OrdinalIgnoreCase);
        private AutomationConfig _config = new AutomationConfig();
        private DateTime _configStamp = DateTime.MinValue;
        private string? _reportedBadConfig;
        private readonly object _sync = new object();
        private readonly HashSet<string> _seenDown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public AgentRunner(IAgentHost host) => _host = host;

        public AutomationConfig Config => _config;

        /// <summary>Seconds between passes when nothing wakes the agent earlier.</summary>
        public int IntervalSeconds => _config.Agent.IntervalSeconds;

        public TickReport Tick(AgentEvent evt)
        {
            var report = new TickReport();
            using var pass = _host.EnterPass();
            if (pass is null)
            {
                Say(report, "info", "Another agent pass is still running; this one was skipped.");
                return report;
            }

            var now = _host.UtcNow;
            ReloadConfig(report);
            var file = _host.LoadState();
            if (evt == AgentEvent.Boot)
            {
                file.LastBootId = _host.BootId;
            }

            if (CheckPause(report))
            {
                // Keep the heartbeat and mark a skipped boot as seen, but preserve run times and history.
                file.LastTickUtc = now;
                _host.SaveState(file);
                return report;
            }

            var observations = _host.Observe().ToList();
            var covered = CoveredByRules(observations);
            var changedBySchedule = false;
            foreach (var entry in ScheduleEngine.Due(_config.Schedules, evt, now, file.ScheduleLastRunUtc))
            {
                changedBySchedule |= RunSchedule(entry, observations, covered, report);
                if (report.Paused) break;
                file.ScheduleLastRunUtc[entry.Name] = now;
            }

            if (changedBySchedule)
            {
                observations = _host.Observe().ToList();
            }

            HashSet<string> sawDown;
            lock (_sync)
            {
                sawDown = new HashSet<string>(_seenDown, StringComparer.OrdinalIgnoreCase);
                _seenDown.Clear();
                _known = new HashSet<string>(observations.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            }

            foreach (var adapter in observations)
            {
                if (report.Paused) break;
                RunRules(adapter, file, report, now, sawDown.Contains(adapter.Id));
            }

            file.LastTickUtc = now;
            file.LastMessage = report.Messages.LastOrDefault() ?? file.LastMessage;
            _host.SaveState(file);
            return report;
        }

        /// <summary>Runs one schedule now, whatever its trigger says. Returns what it did.</summary>
        public TickReport RunScheduleNow(string name)
        {
            var report = new TickReport();
            using var pass = _host.EnterPass();
            if (pass is null)
            {
                Say(report, "info", "Another agent pass is still running; try again in a minute.");
                return report;
            }

            if (CheckPause(report)) return report;
            ReloadConfig(report);
            var entry = _config.Schedules.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DzmacException($"There is no schedule named '{name}'.");
            var file = _host.LoadState();
            var observations = _host.Observe().ToList();
            RunSchedule(entry, observations, CoveredByRules(observations), report);
            if (report.Paused) return report;
            file.ScheduleLastRunUtc[entry.Name] = _host.UtcNow;
            _host.SaveState(file);
            return report;
        }

        private HashSet<string> CoveredByRules(IEnumerable<AdapterObservation> observations)
            => new HashSet<string>(observations.Where(a => _config.Rules.Any(rule => rule.Enabled && rule.Adapter.Matches(a))).Select(a => a.Id),
                StringComparer.OrdinalIgnoreCase);

        /// <summary>What the rules would do for this adapter now, without changing anything.</summary>
        public RuleDecision Plan(AdapterObservation adapter)
        {
            ReloadConfig(new TickReport());
            return RuleEngine.Plan(_config.Rules, adapter, _host.UtcNow, _host.Secret,
                rule => _host.RandomAddress(adapter, rule.Mode, rule.Force02));
        }

        private void ReloadConfig(TickReport report)
        {
            var stamp = _host.ConfigStamp;
            if (stamp == _configStamp)
            {
                return;
            }

            try
            {
                _config = _host.LoadConfig();
                _configStamp = stamp;
                _reportedBadConfig = null;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
            {
                // Keep running on the last good configuration and say so once.
                _configStamp = stamp;
                if (_reportedBadConfig != ex.Message)
                {
                    _reportedBadConfig = ex.Message;
                    Say(report, "warning", "The automation file could not be read, so the previous rules stay in force: " + ex.Message);
                }
            }
        }

        /// <summary>
        ///     Called on every Windows network-change event: remembers which known adapters are down at this moment, so a
        ///     reconnect that finishes before the next pass still counts as a new connection.
        /// </summary>
        public void NoteNetworkChange()
        {
            ISet<string> up;
            try
            {
                up = _host.ConnectedIds();
            }
            catch (System.Net.NetworkInformation.NetworkInformationException)
            {
                return;
            }

            lock (_sync)
            {
                foreach (var id in _known.Where(id => !up.Contains(id)))
                {
                    _seenDown.Add(id);
                }
            }
        }

        private void RunRules(AdapterObservation adapter, AgentStateFile file, TickReport report, DateTime now, bool sawDisconnect = false)
        {
            if (!_states.TryGetValue(adapter.Id, out var state))
            {
                state = new AdapterState();
                if (file.Backoff.TryGetValue(adapter.Id, out var saved))
                {
                    state.Failures = saved.Failures;
                    state.BackoffUntilUtc = saved.UntilUtc;
                    state.RefusedKey = saved.RefusedKey;
                }

                _states[adapter.Id] = state;
            }

            var decision = RuleEngine.Decide(_config.Rules, adapter, state, now, _host.Secret,
                rule => _host.RandomAddress(adapter, rule.Mode, rule.Force02), sawDisconnect);
            if (decision.Kind == DecisionKind.None || decision.Rule is null)
            {
                return;
            }

            if (adapter.Kind == AdapterKind.WiFi && _host.HotspotActive())
            {
                Say(report, "info", $"{adapter.Name}: rule '{decision.Rule.Name}' waits because Mobile Hotspot is on.");
                return;
            }

            if (CheckPause(report)) return;
            var source = "rule";
            MacOperationResult result;
            try
            {
                result = decision.Kind == DecisionKind.Restore
                    ? _host.Restore(adapter, source)
                    : _host.Change(adapter, decision.Target!, source, decision.Rule.Policy == RulePolicy.Random ? "random" : "change", _config.Agent.RollbackSeconds);
            }
            catch (Exception ex) when (ex is DzmacException || ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException
                || ex is System.Management.ManagementException || ex is System.ComponentModel.Win32Exception)
            {
                result = new MacOperationResult { Success = false, Code = MacResultCodes.Failed, Message = ex.Message };
            }

            state.RecordAttempt(decision, result.Success, now);
            Remember(file, adapter.Id, state);
            if (result.Success)
            {
                report.Changes++;
                Say(report, "info", $"{adapter.Name}: rule '{decision.Rule.Name}' ({decision.Reason}): {result.Message}");
                var after = _host.WaitForReconnect(adapter.Id, TimeSpan.FromSeconds(30));
                state.Absorb(after ?? adapter, _host.UtcNow);
            }
            else
            {
                report.Failures++;
                Say(report, "warning", $"{adapter.Name}: rule '{decision.Rule.Name}' ({decision.Reason}) did not work: {result.Message}");
                var after = _host.WaitForReconnect(adapter.Id, TimeSpan.FromSeconds(15));
                state.Absorb(after ?? adapter, _host.UtcNow);
            }
        }

        private bool RunSchedule(ScheduleEntry entry, IReadOnlyList<AdapterObservation> adapters, ISet<string> coveredByRules, TickReport report)
        {
            var any = false;
            foreach (var adapter in adapters.Where(entry.Adapter.Matches))
            {
                if (coveredByRules.Contains(adapter.Id))
                {
                    Say(report, "info", $"{adapter.Name}: schedule '{entry.Name}' skipped because a rule covers this adapter.");
                    continue;
                }

                if (adapter.Kind == AdapterKind.WiFi && _host.HotspotActive())
                {
                    Say(report, "info", $"{adapter.Name}: schedule '{entry.Name}' skipped because Mobile Hotspot is on.");
                    continue;
                }

                try
                {
                    if (CheckPause(report)) break;
                    var target = _host.RandomAddress(adapter, entry.Mode, entry.Force02);
                    var result = _host.Change(adapter, target, "schedule", "random", _config.Agent.RollbackSeconds);
                    if (result.Success)
                    {
                        any = true;
                        report.Changes++;
                        Say(report, "info", $"{adapter.Name}: schedule '{entry.Name}': {result.Message}");
                        var after = _host.WaitForReconnect(adapter.Id, TimeSpan.FromSeconds(30));
                        if (_states.TryGetValue(adapter.Id, out var state))
                        {
                            state.Absorb(after ?? adapter, _host.UtcNow);
                        }
                    }
                    else
                    {
                        report.Failures++;
                        Say(report, "warning", $"{adapter.Name}: schedule '{entry.Name}' did not work: {result.Message}");
                    }
                }
                catch (Exception ex) when (ex is DzmacException || ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException
                    || ex is System.Management.ManagementException || ex is System.ComponentModel.Win32Exception)
                {
                    report.Failures++;
                    Say(report, "warning", $"{adapter.Name}: schedule '{entry.Name}' failed: {ex.Message}");
                }
            }

            return any;
        }

        private static void Remember(AgentStateFile file, string adapterId, AdapterState state)
        {
            if (state.Failures == 0 && state.RefusedKey is null)
            {
                file.Backoff.Remove(adapterId);
                return;
            }

            file.Backoff[adapterId] = new AdapterBackoff { Failures = state.Failures, UntilUtc = state.BackoffUntilUtc, RefusedKey = state.RefusedKey };
        }

        // Recheck before each change because another adapter's reconnect can take a full minute.
        // Leave an in-flight operation free to finish or roll back.
        private bool CheckPause(TickReport report)
        {
            if (report.Paused) return true;
            try
            {
                var status = _host.Pause;
                if (!status.IsPaused) return false;
                report.Messages.Add(status.Description);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                report.Failures++;
                Say(report, "error", "Automation blocked. Cannot read the pause setting. " + ex.Message);
            }

            report.Paused = true;
            return true;
        }

        private void Say(TickReport report, string level, string message)
        {
            report.Messages.Add(message);
            _host.Log(level, message);
        }

        /// <summary>Runs passes until cancelled, waking early when <paramref name="wake"/> is signalled (a network change).</summary>
        public void Run(CancellationToken cancel, WaitHandle wake, Action<TickReport>? onTick = null)
        {
            var first = true;
            while (!cancel.IsCancellationRequested)
            {
                var evt = first && _host.LoadState().LastBootId != _host.BootId ? AgentEvent.Boot : AgentEvent.Tick;
                first = false;
                try
                {
                    var report = Tick(evt);
                    onTick?.Invoke(report);
                }
                catch (Exception ex) when (ex is DzmacException || ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException
                    || ex is System.Management.ManagementException || ex is System.ComponentModel.Win32Exception || ex is System.Net.NetworkInformation.NetworkInformationException)
                {
                    _host.Log("error", "The agent pass failed and will be tried again: " + ex.Message);
                }

                var woke = WaitHandle.WaitAny(new[] { cancel.WaitHandle, wake }, TimeSpan.FromSeconds(Math.Max(5, IntervalSeconds)));
                if (woke == 1)
                {
                    // A network change: let the connection settle (address, gateway) before looking at it.
                    cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(3));
                }
            }
        }
    }
}
