using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Cli.Commands
{
    /// <summary>rule, schedule and agent: per-network address rules, scheduled randomization and the background agent that applies them.</summary>
    internal static class AutomationCommands
    {
        // ------------------------------------------------------------------ rule

        public static int Rule(CliContext c)
        {
            var sub = c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? "list";
            switch (sub)
            {
                case "list":
                    return RuleList(c);
                case "add":
                    return RuleAdd(c);
                case "remove":
                case "enable":
                case "disable":
                    return RuleChange(c, sub);
                case "test":
                    return RuleTest(c);
                default:
                    throw new UsageException("Use list, add, remove, enable, disable or test.");
            }
        }

        private static int RuleList(CliContext c)
        {
            var config = AutomationStore.Load();
            var json = CliContext.Ok();
            json["rules"] = config.Rules.Select(RuleJson).ToList();
            var lines = config.Rules.Count == 0
                ? new[] { "No rules. Add one with: omac rule add <name> --adapter kind:wifi --any --stable" }
                : config.Rules.Select(rule => rule.Describe()).ToArray();
            c.Result(json, lines);
            return ExitCodes.Success;
        }

        private static int RuleAdd(CliContext c)
        {
            var name = Name(c, "rule");
            var (spec, label) = ResolveAdapter(c, c.Args.Require("adapter", "a connection, or kind:wifi, kind:ethernet or kind:physical"));
            var match = ReadMatch(c);
            var rule = new AddressRule { Name = name, Adapter = spec, AdapterLabel = label, Match = match, CreatedUtc = DateTime.UtcNow };
            ReadPolicy(c, rule);
            if (rule.Policy == RulePolicy.Fixed && spec.Kind == "wifi" && rule.FixedAddress is { } fixedAddress
                && !LinkAddressVerification.IsLocallyAdministeredUnicast(fixedAddress))
            {
                c.Warn("Many Wi-Fi adapters only accept addresses whose second hex digit is 2, 6, A or E (for example 02-...). If this one refuses it, the rule will be left alone after three tries.");
            }

            EditConfig(c, "Saving a rule", config =>
            {
                if (config.Rules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new UsageException($"A rule named '{name}' exists. Remove it first or choose another name.");
                }

                var twin = config.Rules.FirstOrDefault(r => r.Adapter.Text == rule.Adapter.Text && r.Match.Kind == match.Kind
                    && string.Equals(r.Match.Value, match.Value, StringComparison.Ordinal));
                if (twin is not null)
                {
                    throw new UsageException($"Rule '{twin.Name}' already covers the same adapter and network. Remove it first.");
                }

                config.Rules.Add(rule);
            });
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "add rule " + rule.Describe());
            }

            var message = $"Rule '{name}' saved. {AgentHint()}";
            var json = CliContext.Ok("ok", message);
            json["rule"] = RuleJson(rule);
            c.Result(json, rule.Describe(), message);
            return ExitCodes.Success;
        }

        private static int RuleChange(CliContext c, string action)
        {
            var name = Name(c, "rule");
            EditConfig(c, "Changing a rule", config =>
            {
                var rule = config.Rules.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"There is no rule named '{name}'. Run 'omac rule list'.");
                name = rule.Name;
                if (action == "remove")
                {
                    config.Rules.Remove(rule);
                }
                else
                {
                    rule.Enabled = action == "enable";
                }
            });
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, action + " rule " + name);
            }

            var message = $"Rule '{name}' {(action == "remove" ? "removed" : action == "enable" ? "turned on" : "turned off")}.";
            c.Result(CliContext.Ok("ok", message), message);
            return ExitCodes.Success;
        }

        private static int RuleTest(CliContext c)
        {
            var query = c.Args.Positional(1, "connection");
            using var adapter = AdapterSelector.Resolve(query, c.Vendors, inspect: true, allowDisabled: true);
            var host = new WindowsAgentHost();
            var observation = host.Observe().FirstOrDefault(o => string.Equals(o.Id, adapter.ConfigId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AdapterNotFoundException($"{adapter.Name} is not an adapter the agent looks at (loopback and tunnels are skipped).");
            var runner = new AgentRunner(new ReadOnlyHost(host));
            var decision = runner.Plan(observation);
            var json = CliContext.Ok();
            json["connection"] = adapter.Name;
            json["network"] = observation.Identity.Primary;
            json["connected"] = observation.Connected;
            json["current"] = CliContext.Dashed(observation.Live);
            json["rule"] = decision.Rule?.Name;
            json["decision"] = decision.Kind.ToString().ToLowerInvariant();
            json["target"] = CliContext.Dashed(decision.Target);
            json["reason"] = decision.Reason;
            var lines = new List<string>
            {
                $"{adapter.Name}: {(observation.Connected ? "connected to " + observation.Identity : "not connected")}",
                $"Current address: {CliContext.Dashed(observation.Live) ?? "(none)"}",
                decision.Rule is null ? "No rule applies: " + decision.Reason : $"Rule '{decision.Rule.Name}': {decision.Kind.ToString().ToLowerInvariant()}{(decision.Target is null ? string.Empty : " " + CliContext.Dashed(decision.Target))}: {decision.Reason}",
            };
            c.Result(json, lines.ToArray());
            return ExitCodes.Success;
        }

        // -------------------------------------------------------------- schedule

        public static int Schedule(CliContext c)
        {
            var sub = c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? "list";
            switch (sub)
            {
                case "list":
                    return ScheduleList(c);
                case "add":
                    return ScheduleAdd(c);
                case "remove":
                case "enable":
                case "disable":
                    return ScheduleChange(c, sub);
                case "run":
                    return ScheduleRun(c);
                default:
                    throw new UsageException("Use list, add, remove, enable, disable or run.");
            }
        }

        private static int ScheduleList(CliContext c)
        {
            var config = AutomationStore.Load();
            var json = CliContext.Ok();
            json["schedules"] = config.Schedules.Select(ScheduleJson).ToList();
            var lines = config.Schedules.Count == 0
                ? new[] { "No schedules. Add one with: omac schedule add <name> --adapter kind:wifi --on every:6h" }
                : config.Schedules.Select(schedule => schedule.Describe()).ToArray();
            c.Result(json, lines);
            return ExitCodes.Success;
        }

        private static int ScheduleAdd(CliContext c)
        {
            var name = Name(c, "schedule");
            var (spec, label) = ResolveAdapter(c, c.Args.Require("adapter", "a connection, or kind:wifi, kind:ethernet or kind:physical"));
            ScheduleTrigger trigger;
            try
            {
                trigger = ScheduleTrigger.Parse(c.Args.Require("on", "boot, logon or every:<n>m|h|d"));
            }
            catch (FormatException ex)
            {
                throw new UsageException(ex.Message);
            }

            var mode = c.Args.Get("mode") ?? "laa";
            if (!MacGenerator.TryParseMode(mode, out _, out _))
            {
                throw new UsageException($"Unknown --mode '{mode}'. Use laa, vendor, keep-vendor or brand:<name>.");
            }

            var schedule = new ScheduleEntry { Name = name, Adapter = spec, AdapterLabel = label, On = trigger, Mode = mode, Force02 = c.Args.Has("02") };
            EditConfig(c, "Saving a schedule", config =>
            {
                if (config.Schedules.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new UsageException($"A schedule named '{name}' exists. Remove it first or choose another name.");
                }

                config.Schedules.Add(schedule);
            });
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "add schedule " + schedule.Describe());
            }

            var message = $"Schedule '{name}' saved. {AgentHint()}";
            var json = CliContext.Ok("ok", message);
            json["schedule"] = ScheduleJson(schedule);
            c.Result(json, schedule.Describe(), message);
            return ExitCodes.Success;
        }

        private static int ScheduleChange(CliContext c, string action)
        {
            var name = Name(c, "schedule");
            EditConfig(c, "Changing a schedule", config =>
            {
                var schedule = config.Schedules.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UsageException($"There is no schedule named '{name}'. Run 'omac schedule list'.");
                name = schedule.Name;
                if (action == "remove")
                {
                    config.Schedules.Remove(schedule);
                }
                else
                {
                    schedule.Enabled = action == "enable";
                }
            });
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, action + " schedule " + name);
            }

            var message = $"Schedule '{name}' {(action == "remove" ? "removed" : action == "enable" ? "turned on" : "turned off")}.";
            c.Result(CliContext.Ok("ok", message), message);
            return ExitCodes.Success;
        }

        private static int ScheduleRun(CliContext c)
        {
            var name = Name(c, "schedule");
            var config = AutomationStore.Load();
            var schedule = config.Schedules.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new UsageException($"There is no schedule named '{name}'. Run 'omac schedule list'.");
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "run schedule " + schedule.Name + " now");
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("Running a schedule changes the address now and restarts the connection. Add --yes to confirm.");
            }

            c.RequireAdministrator("Running a schedule");
            var report = new AgentRunner(new WindowsAgentHost()).RunScheduleNow(schedule.Name);
            return Report(c, report, "The schedule made no change.");
        }

        // ----------------------------------------------------------------- agent

        public static int Agent(CliContext c)
        {
            var sub = c.Args.OptionalPositional(0)?.ToLowerInvariant() ?? "status";
            switch (sub)
            {
                case "status":
                    return AgentStatus(c);
                case "pause":
                case "resume":
                    return ChangePause(c, sub);
                case "install":
                    return AgentInstall(c);
                case "uninstall":
                    return AgentUninstall(c);
                case "start":
                case "stop":
                    return AgentStartStop(c, sub);
                case "once":
                    return AgentOnce(c);
                case "run":
                    return AgentRun(c);
                default:
                    throw new UsageException("Use status, install, uninstall, start, stop, pause, resume, once or run.");
            }
        }

        private static int ChangePause(CliContext c, string action)
        {
            if (c.Args.Has("event") || c.Args.Has("service"))
                throw new UsageException("--event and --service cannot be used with pause or resume.");

            var mode = action == "resume" ? PauseMode.None : c.Args.Positional(1, "pause duration").ToLowerInvariant() switch
            {
                "1h" => PauseMode.OneHour,
                "restart" => PauseMode.UntilRestart,
                "indefinite" => PauseMode.UntilResumed,
                _ => throw new UsageException("Choose 1h, restart or indefinite."),
            };
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, mode switch
                {
                    PauseMode.OneHour => "pause rules and schedules for one hour",
                    PauseMode.UntilRestart => "pause rules and schedules until Windows restarts",
                    PauseMode.UntilResumed => "pause rules and schedules until resumed",
                    _ => "resume rules and schedules",
                });
            }

            c.RequireAdministrator("Pausing or resuming automation");
            var status = AutomationPause.Set(mode);
            var json = CliContext.Ok("ok", status.Description);
            AddPauseStatus(json, status);
            c.Result(json, status.Description);
            return ExitCodes.Success;
        }

        private static void AddPauseStatus(Dictionary<string, object?> json, PauseStatus status)
        {
            json["paused"] = status.IsPaused;
            json["pauseMode"] = status.Mode switch
            {
                PauseMode.OneHour => "1h",
                PauseMode.UntilRestart => "restart",
                PauseMode.UntilResumed => "indefinite",
                _ => "none",
            };
            json["pausedUntil"] = status.UntilUtc?.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static int AgentStatus(CliContext c)
        {
            var tasks = AgentTasks.Query();
            tasks.TryGetValue(AgentTasks.ResidentName, out var resident);
            tasks.TryGetValue(AgentTasks.LogonName, out var logon);
            var state = AutomationStore.LoadState();
            string? configProblem = null;
            AutomationConfig? config = null;
            try
            {
                config = AutomationStore.Load();
            }
            catch (InvalidDataException ex)
            {
                configProblem = ex.Message;
            }

            var json = CliContext.Ok();
            var pause = AutomationPause.GetStatus();
            AddPauseStatus(json, pause);
            json["installed"] = resident?.Installed == true;
            json["running"] = resident?.Running == true;
            json["enabled"] = resident?.Enabled == true;
            json["logonTaskInstalled"] = logon?.Installed == true;
            json["program"] = resident?.Program;
            json["lastPass"] = state.LastTickUtc?.ToString("o");
            json["lastMessage"] = state.LastMessage;
            json["rules"] = config?.Rules.Count ?? 0;
            json["schedules"] = config?.Schedules.Count ?? 0;
            json["configProblem"] = configProblem;
            var lines = new List<string>
            {
                resident?.Installed == true
                    ? $"Agent: installed, {(resident.Running ? "running" : "not running")}{(resident.Enabled ? string.Empty : ", disabled")}"
                    : "Agent: not installed (rules and schedules do nothing until you run: omac agent install --yes)",
                logon?.Installed == true ? "Sign-in task: installed" : "Sign-in task: not installed",
                pause.Description,
                $"Rules: {config?.Rules.Count ?? 0}   Schedules: {config?.Schedules.Count ?? 0}",
                state.LastTickUtc is { } last ? $"Last pass: {last.ToLocalTime():yyyy-MM-dd HH:mm:ss}" + (state.LastMessage is null ? string.Empty : " - " + state.LastMessage) : "Last pass: never",
            };
            if (configProblem is not null)
            {
                lines.Add("Problem: " + configProblem);
            }

            c.Result(json, lines.ToArray());
            return ExitCodes.Success;
        }

        private static int AgentInstall(CliContext c)
        {
            var program = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "omac.exe");
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "install the OpenMAC agent tasks (run as SYSTEM) for " + program);
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("This installs two background tasks (run as SYSTEM) that change MAC addresses by your rules and schedules. Add --yes to confirm.");
            }

            c.RequireAdministrator("Installing the agent");
            if (AgentTasks.CheckProgram(program) is { } problem)
            {
                throw new AppException(problem);
            }

            SecureDirectory.Ensure(AutomationStore.Folder);
            AutomationStore.GetOrCreateSecret();
            AutomationStore.Load();
            AgentTasks.Install(program);
            var message = "The agent is installed and started. It runs at start-up and at every sign-in. Remove it with: omac agent uninstall --yes";
            c.Result(CliContext.Ok("ok", message), message);
            return ExitCodes.Success;
        }

        private static int AgentUninstall(CliContext c)
        {
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "remove the OpenMAC agent tasks");
            }

            if (!c.Args.Yes)
            {
                throw new UsageException("Add --yes to remove the agent. Your rules, schedules and the machine key are kept.");
            }

            c.RequireAdministrator("Removing the agent");
            AgentTasks.Uninstall();
            var message = "The agent was removed. Rules, schedules and the machine key were kept in " + AutomationStore.Folder + ".";
            c.Result(CliContext.Ok("ok", message), message);
            return ExitCodes.Success;
        }

        private static int AgentStartStop(CliContext c, string action)
        {
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, action + " the agent");
            }

            c.RequireAdministrator("Starting or stopping the agent");
            if (action == "start")
            {
                AgentTasks.StartResident();
            }
            else
            {
                AgentTasks.StopResident();
            }

            var message = action == "start" ? "The agent was started." : "The agent was stopped.";
            c.Result(CliContext.Ok("ok", message), message);
            return ExitCodes.Success;
        }

        private static int AgentOnce(CliContext c)
        {
            var text = c.Args.Get("event") ?? "tick";
            if (!Enum.TryParse<AgentEvent>(text, true, out var evt))
            {
                throw new UsageException("--event is tick, boot or logon.");
            }

            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "run one agent pass (" + text + ")");
            }

            c.RequireAdministrator("Running the agent");
            var report = new AgentRunner(new WindowsAgentHost()).Tick(evt);
            return Report(c, report, "The rules and schedules needed no change.");
        }

        private static int AgentRun(CliContext c)
        {
            if (c.DryRun)
            {
                return ManagementCommands.Preview(c, "run the agent until stopped");
            }

            c.RequireAdministrator("Running the agent");
            using var instance = OperationLock.Acquire(TimeSpan.Zero, OperationLock.AgentInstanceName);
            if (instance is null)
            {
                throw new AppException("The agent is already running. Use 'omac agent stop' first, or 'omac agent once' for a single pass.");
            }

            using var cancel = new CancellationTokenSource();
            using var wake = new AutoResetEvent(false);
            ConsoleCancelEventHandler stop = (_, e) =>
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            var runner = new AgentRunner(new WindowsAgentHost());
            NetworkAddressChangedEventHandler changed = (_, _) =>
            {
                runner.NoteNetworkChange();
                wake.Set();
            };
            NetworkAvailabilityChangedEventHandler availability = (_, _) =>
            {
                runner.NoteNetworkChange();
                wake.Set();
            };
            Console.CancelKeyPress += stop;
            NetworkChange.NetworkAddressChanged += changed;
            NetworkChange.NetworkAvailabilityChanged += availability;
            try
            {
                Diagnostics.Info("agent_started", ("mode", c.Args.Has("service") ? "service" : "console"));
                c.Say("OpenMAC agent running. Press Ctrl+C to stop.");
                runner.Run(cancel.Token, wake, report =>
                {
                    foreach (var message in report.Messages)
                    {
                        c.Say(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
                    }
                });
                return ExitCodes.Success;
            }
            finally
            {
                Console.CancelKeyPress -= stop;
                NetworkChange.NetworkAddressChanged -= changed;
                NetworkChange.NetworkAvailabilityChanged -= availability;
                Diagnostics.Info("agent_stopped");
            }
        }

        // --------------------------------------------------------------- helpers

        private static void EditConfig(CliContext c, string operation, Action<AutomationConfig> edit)
        {
            if (c.DryRun)
            {
                var preview = AutomationStore.Load();
                edit(preview);
                preview.Validate();
                return;
            }

            c.RequireAdministrator(operation);
            AutomationStore.Update(edit);
        }

        private static int Report(CliContext c, TickReport report, string nothing)
        {
            var json = report.Failures == 0 ? CliContext.Ok() : CliContext.Error("partial", "Some changes did not work.");
            json["paused"] = report.Paused;
            json["changes"] = report.Changes;
            json["failures"] = report.Failures;
            json["messages"] = report.Messages.ToList();
            c.Result(json, report.Messages.Count == 0 ? new[] { nothing } : report.Messages.ToArray());
            return report.Failures == 0 ? ExitCodes.Success : ExitCodes.Failed;
        }

        private static string Name(CliContext c, string what)
        {
            try
            {
                return AutomationConfig.CheckName(c.Args.Positional(1, what + " name"), what);
            }
            catch (FormatException ex)
            {
                throw new UsageException(ex.Message);
            }
        }

        private static (AdapterSpec Spec, string? Label) ResolveAdapter(CliContext c, string text)
        {
            try
            {
                if (text.StartsWith("kind:", StringComparison.OrdinalIgnoreCase))
                {
                    return (AdapterSpec.Parse(text), null);
                }
            }
            catch (FormatException ex)
            {
                throw new UsageException(ex.Message);
            }

            using var adapter = AdapterSelector.Resolve(text, c.Vendors, inspect: true, allowDisabled: true);
            return (AdapterSpec.Parse(adapter.ConfigId), adapter.Name);
        }

        private static NetworkMatch ReadMatch(CliContext c)
        {
            var ssid = c.Args.Get("ssid");
            var gateway = c.Args.Get("gateway-mac");
            var any = c.Args.Has("any");
            if ((ssid is null ? 0 : 1) + (gateway is null ? 0 : 1) + (any ? 1 : 0) != 1)
            {
                throw new UsageException("Choose exactly one of --ssid <name>, --gateway-mac <router address> or --any.");
            }

            try
            {
                if (ssid is not null)
                {
                    return new NetworkMatch(MatchKind.Ssid, AutomationConfig.CheckSsid(ssid));
                }

                if (gateway is not null)
                {
                    var hex = gateway.Replace("-", string.Empty).Replace(":", string.Empty);
                    if (!MacAddress.IsValidMac(hex))
                    {
                        throw new FormatException("--gateway-mac must be six hex pairs, such as 00-11-22-33-44-55.");
                    }

                    return new NetworkMatch(MatchKind.GatewayMac, new MacAddress(hex).ToString(MacAddress.MacDelimiter.Dash));
                }
            }
            catch (FormatException ex)
            {
                throw new UsageException(ex.Message);
            }

            return NetworkMatch.Any;
        }

        private static void ReadPolicy(CliContext c, AddressRule rule)
        {
            var fixedText = c.Args.Get("fixed");
            var stable = c.Args.Has("stable");
            var random = c.Args.Has("random");
            var factory = c.Args.Has("factory");
            if ((fixedText is null ? 0 : 1) + (stable ? 1 : 0) + (random ? 1 : 0) + (factory ? 1 : 0) != 1)
            {
                throw new UsageException("Choose exactly one of --fixed <mac>, --stable, --random or --factory.");
            }

            if ((c.Args.Has("mode") || c.Args.Has("02")) && !random)
            {
                throw new UsageException("--mode and --02 go with --random.");
            }

            if (fixedText is not null)
            {
                var hex = fixedText.Replace("-", string.Empty).Replace(":", string.Empty).ToUpperInvariant();
                if (!MacAddress.IsValidMac(hex))
                {
                    throw new UsageException($"'{fixedText}' is not a MAC address. Use six hex pairs such as 02-11-22-33-44-55.");
                }

                rule.Policy = RulePolicy.Fixed;
                rule.FixedAddress = new MacAddress(hex);
                if ((Convert.ToByte(hex.Substring(0, 2), 16) & 0x01) != 0)
                {
                    throw new UsageException("A multicast address (odd first octet) cannot be an adapter's address.");
                }
            }
            else if (stable)
            {
                rule.Policy = RulePolicy.Stable;
            }
            else if (random)
            {
                rule.Policy = RulePolicy.Random;
                rule.Mode = c.Args.Get("mode") ?? "laa";
                rule.Force02 = c.Args.Has("02");
                if (!MacGenerator.TryParseMode(rule.Mode, out _, out _))
                {
                    throw new UsageException($"Unknown --mode '{rule.Mode}'. Use laa, vendor, keep-vendor or brand:<name>.");
                }
            }
            else
            {
                rule.Policy = RulePolicy.Factory;
            }
        }

        private static string AgentHint()
        {
            try
            {
                var tasks = AgentTasks.Query();
                if (tasks.TryGetValue(AgentTasks.ResidentName, out var resident) && resident.Installed)
                {
                    return resident.Running ? "The running agent picks it up within a minute." : "Start the agent with: omac agent start";
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is System.Reflection.TargetInvocationException)
            {
                Diagnostics.Debug("agent_hint_failed", ("detail", ex.Message));
            }

            return "The agent is not installed yet: run 'omac agent install --yes' to turn it on.";
        }

        private static Dictionary<string, object?> RuleJson(AddressRule rule) => new Dictionary<string, object?>
        {
            ["name"] = rule.Name,
            ["enabled"] = rule.Enabled,
            ["adapter"] = rule.Adapter.Text,
            ["adapterLabel"] = rule.AdapterLabel,
            ["match"] = rule.Match.Kind switch { MatchKind.Ssid => "ssid", MatchKind.GatewayMac => "gateway-mac", _ => "any" },
            ["matchValue"] = rule.Match.Value,
            ["policy"] = rule.Policy.ToString().ToLowerInvariant(),
            ["mac"] = CliContext.Dashed(rule.FixedAddress),
            ["mode"] = rule.Mode,
            ["force02"] = rule.Force02,
        };

        private static Dictionary<string, object?> ScheduleJson(ScheduleEntry schedule) => new Dictionary<string, object?>
        {
            ["name"] = schedule.Name,
            ["enabled"] = schedule.Enabled,
            ["adapter"] = schedule.Adapter.Text,
            ["adapterLabel"] = schedule.AdapterLabel,
            ["on"] = schedule.On.ToString(),
            ["mode"] = schedule.Mode,
            ["force02"] = schedule.Force02,
        };

        /// <summary>A host that only observes: it lets <c>rule test</c> use the real engine without touching an adapter.</summary>
        private sealed class ReadOnlyHost : IAgentHost
        {
            private readonly WindowsAgentHost _real;

            public ReadOnlyHost(WindowsAgentHost real) => _real = real;

            public DateTime UtcNow => _real.UtcNow;

            public string BootId => _real.BootId;

            public PauseStatus Pause => _real.Pause;

            public DateTime ConfigStamp => _real.ConfigStamp;

            public IReadOnlyList<AdapterObservation> Observe() => _real.Observe();

            public AdapterObservation? WaitForReconnect(string adapterId, TimeSpan timeout) => null;

            public MacOperationResult Change(AdapterObservation adapter, MacAddress target, string source, string action, int rollbackSeconds)
                => throw new InvalidOperationException("rule test does not change adapters.");

            public MacOperationResult Restore(AdapterObservation adapter, string source)
                => throw new InvalidOperationException("rule test does not change adapters.");

            public MacAddress RandomAddress(AdapterObservation adapter, string mode, bool force02) => _real.RandomAddress(adapter, mode, force02);

            public bool HotspotActive() => false;

            public AutomationConfig LoadConfig() => _real.LoadConfig();

            // A read-only look never creates the machine key; without it a stable rule says so.
            public byte[]? Secret() => AutomationStore.TryReadSecret();

            public AgentStateFile LoadState() => new AgentStateFile();

            public void SaveState(AgentStateFile state)
            {
            }

            public void Log(string level, string message)
            {
            }

            public IDisposable? EnterPass() => new Nothing();

            public ISet<string> ConnectedIds() => _real.ConnectedIds();

            private sealed class Nothing : IDisposable
            {
                public void Dispose()
                {
                }
            }
        }
    }
}
