using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Dzmac.Core;

namespace Dzmac.Cli.Commands
{
    /// <summary>
    ///     The verb command line (<c>omac list</c>, <c>omac random Wi-Fi</c>, ...). The verb commands are
    ///     described in the help below, with --json output and documented exit codes. Legacy options are still
    ///     handled by <see cref="CliHandler"/>.
    /// </summary>
    internal static class CommandRouter
    {
        private sealed class Command
        {
            public Command(string usage, string summary, Func<CliContext, int> run)
            {
                Usage = usage;
                Summary = summary;
                Run = run;
            }

            public string Usage { get; }
            public string Format(string prefix) => prefix + Usage.Replace("\n", Environment.NewLine + "  ")
                + Environment.NewLine + "      " + Summary.Replace("\n", Environment.NewLine + "      ");
            public string Summary { get; }
            public Func<CliContext, int> Run { get; }
        }

        private static readonly Dictionary<string, Command> Commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<(string Group, string[] Verbs)> Groups = new List<(string, string[])>();

        static CommandRouter()
        {
            Group("Adapters and MAC addresses",
                ("list", "list [--physical|--all]", "List connections. Use --all to include IP-only tunnels for inspection.", AdapterCommands.List),
                ("show", "show <connection>", "Show one connection: addresses, IP settings and whether MAC changes work.", AdapterCommands.Show),
                ("set", "set <connection> <mac> [--no-restart]\n    [--temporary] [--prefix-retry] [--rollback <seconds>]", "Change the MAC address and check that the adapter uses it.", AdapterCommands.Set),
                ("random", "random <connection> [--mode laa|vendor|keep-vendor|brand:<name>] [--02] [--no-restart]\n    [--temporary] [--prefix-retry] [--rollback <seconds>]", "Change to a random MAC address.", AdapterCommands.Random),
                ("restore", "restore <connection> [--no-restart]", "Go back to the factory MAC address.", AdapterCommands.Restore),
                ("restore-all", "restore-all [--no-restart]", "Restore every connection whose MAC address was changed.", AdapterCommands.RestoreAll),
                ("enable", "enable <connection> [--timeout <seconds>]", "Enable a network adapter.", c => AdapterCommands.SetEnabled(c, true)),
                ("disable", "disable <connection> [--timeout <seconds>]", "Disable a network adapter.", c => AdapterCommands.SetEnabled(c, false)),
                ("restart", "restart <connection> [--timeout <seconds>]", "Disable and enable a network adapter.", AdapterCommands.Restart));
            Group("Network configuration",
                ("ip", "ip <connection> [address/mask,...|add <address/prefix>|remove <address>] [--ipv6]", "Read or set IP addresses. Use prefix lengths for IPv6.", ManagementCommands.Network),
                ("dns", "dns <connection> [server,...|add|remove|up|down <server>] [--ipv6]", "Read or set ordered DNS servers.", ManagementCommands.Network),
                ("gateway", "gateway <connection> [address/metric,...|add <gateway/metric>|remove <gateway>] [--ipv6]", "Read or set gateways.", ManagementCommands.Network),
                ("dhcp", "dhcp <connection> [enable|disable|release|renew] [--ipv6]", "Read or change DHCP settings.", ManagementCommands.Network),
                ("proxy", "proxy [show|off|set <host:port>]", "Manage this user's Windows manual proxy.", ManagementCommands.Proxy),
                ("preset", "preset list | show <name> | apply <name> <connection> [--file <path>]\n" +
                    "preset export <path> [--file <path>] | defaults <path> | associate --yes\n" +
                    "preset rename <old> <new> | remove <name> | import <path>\n" +
                    "    [--file <path>] --output <new.tpf>\n" +
                    "preset create|edit <name> [--file <path>] --output <new.tpf>\n" +
                    "    [--ip4 <address/mask,...|dhcp|exclude>] [--gw4 <address/metric,...|exclude>]\n" +
                    "    [--ip6 <address/prefix,...|dhcp|exclude>] [--gw6 <address/metric,...|exclude>]\n" +
                    "    [--dns4 <servers|clear|exclude>] [--dns6 <servers|clear|exclude>]\n" +
                    "    [--proxy <host:port|off|exclude>] [--address-mode original|exclude]",
                    "Create starts a new collection unless --file is given. Edit preserves omitted fields.\n" +
                    "Legacy CPF import reads network settings only.", ManagementCommands.Preset));
            Group("Adapter tools",
                ("traffic", "traffic <connection> [--count <samples>]", "Sample receive and transmit rates at one-second intervals.", ManagementCommands.Traffic),
                ("cleanup", "cleanup <config-guid> --yes", "Remove registry information for a physically absent adapter.\nReinstalling the driver may be necessary.", ManagementCommands.Cleanup));
            Group("Maintenance",
                ("settings", "settings [show|set <key> <true|false>|import <file>|export <file>]", "Read or change updates, tray, animation, association, kilobytes,\nall-adapters, check-connection, dark-mode or start-with-windows.", ManagementCommands.Settings),
                ("vendor", "vendor [status|lookup <prefix>|search <name>|update] [--count N]", "Search the IEEE vendor list or refresh it.", ManagementCommands.Vendor),
                ("update", "update [check|download|install --yes]", "Check GitHub releases and verify the setup checksum.", ManagementCommands.Update),
                ("report", "report [--output <path>]", "Export the same network report as the main window.", ManagementCommands.Report),
                ("support-info", "support-info [--output <path>]", "Collect limited local diagnostics for review.", ManagementCommands.Report),
                ("privacy", "privacy [status]\n" +
                    "privacy hostname [show|random|set <name>|restore] [--style desktop|laptop] [--yes]\n" +
                    "privacy duid [show|reset|restore] [--yes]\n" +
                    "privacy ipv6 [show|harden] [--yes]",
                    "Show what still identifies this computer after a MAC change: the computer name,\nthe DHCPv6 identifier and IPv6 privacy settings. Changes need --yes.", PrivacyCommands.Privacy),
                ("hotspot", "hotspot [status|sync <connection>|unsync] [--yes] [--force]", "Read Mobile Hotspot status. sync copies a Wi-Fi adapter's address to the\nhotspot's virtual adapters (experimental).", PrivacyCommands.Hotspot));
            Group("Automation",
                ("rule", "rule [list]\n" +
                    "rule add <name> --adapter <connection|kind:wifi|kind:ethernet|kind:physical>\n" +
                    "    --ssid <network name> | --gateway-mac <router address> | --any\n" +
                    "    --fixed <mac> | --stable | --random | --factory   [--mode <mode>] [--02]\n" +
                    "rule remove|enable|disable <name>\n" +
                    "rule test <connection>",
                    "Address rules per network. --stable gives each network its own private address that is\nthe same every time. The agent applies them (see agent).", AutomationCommands.Rule),
                ("schedule", "schedule [list]\n" +
                    "schedule add <name> --adapter <connection|kind:wifi|kind:ethernet|kind:physical>\n" +
                    "    --on <boot|logon|every:<n>m|h|d> [--mode <mode>] [--02]\n" +
                    "schedule remove|enable|disable <name>\n" +
                    "schedule run <name> --yes",
                    "Scheduled random addresses. The agent runs them; adapters covered by a rule are skipped.", AutomationCommands.Schedule),
                ("agent", "agent [status]\n" +
                    "agent install|uninstall --yes\n" +
                    "agent start|stop\n" +
                    "agent pause 1h|restart|indefinite\n" +
                    "agent resume\n" +
                    "agent once [--event tick|boot|logon] [--service]\n" +
                    "agent run [--service]",
                    "The background agent applies rules and schedules. install adds two tasks that run as SYSTEM.\nNothing runs until you install it.", AutomationCommands.Agent));
            Group("History",
                ("history", "history [connection] [--count <n>] | history clear --yes", "Show (or clear) the list of MAC address changes.", MiscCommands.History));
            Group("Other",
                ("gui", "gui [file.tpf]", "Open the desktop app or preview a preset file without applying it.", MiscCommands.Gui),
                ("version", "version", "Show the OpenMAC version.", MiscCommands.Version),
                ("help", "help [command]", "Show help for all commands or one command.", Help));
        }

        public static bool IsCommand(string? verb) => verb is not null && Commands.ContainsKey(verb.Trim());

        /// <summary>Runs a verb command; returns the exit code.</summary>
        public static int Run(string[] args, TextWriter? output = null, TextWriter? error = null)
        {
            output ??= Console.Out;
            error ??= Console.Error;
            var parsed = new CommandArgs(args);
            var resultFile = parsed.Get("result-file");
            // The elevated copy writes its result into the user's temp folder; refuse if that folder is a link, which
            // could point the write at a protected location.
            if (parsed.Has("result-file") && (resultFile == null || !CliContext.IsElevated || TempFolderIsLink() ||
                !string.Equals(Path.GetDirectoryName(resultFile), Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(resultFile), @"^openmac-[a-f0-9]{32}\.txt$") || File.Exists(resultFile)))
            {
                using var invalid = new CliContext(parsed, output, error);
                return Fail(invalid, ExitCodes.Usage, "usage", "Reserved option.");
            }
            if (resultFile is not null)
            {
                // The elevated copy started by --elevate writes its output to a file the caller prints.
                using var capture = new StringWriter();
                using var warnings = new StringWriter();
                var code = RunParsed(parsed, capture, warnings);
                using var file = new FileStream(resultFile, FileMode.CreateNew, FileAccess.Write);
                using var writer = new StreamWriter(file, new UTF8Encoding(false));
                writer.Write(capture.GetStringBuilder().Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + capture + warnings);
                return code;
            }

            if (parsed.Has("elevate") && !parsed.DryRun && !CliContext.IsElevated)
            {
                if (!Commands.TryGetValue(parsed.Verb, out var command))
                    return RunParsed(parsed, output, error);
                try { parsed.Validate(command.Usage); }
                catch (UsageException) { return RunParsed(parsed, output, error); }
                return RunElevated(args, output, error);
            }

            return RunParsed(parsed, output, error);
        }

        private static int RunParsed(CommandArgs parsed, TextWriter output, TextWriter error)
        {
            if (!Commands.TryGetValue(parsed.Verb, out var command))
            {
                using var unknown = new CliContext(parsed, output, error);
                return Fail(unknown, ExitCodes.Usage, "usage", $"Unknown command '{parsed.Verb}'. Run 'omac help' for the list of commands.");
            }

            using var context = new CliContext(parsed, output, error);
            if (parsed.Has("help") && parsed.Verb != "help")
            {
                PrintHelp(context, command.Format("Usage: omac "));
                return ExitCodes.Success;
            }

            try
            {
                parsed.Validate(command.Usage);
                return command.Run(context);
            }
            catch (UsageException ex)
            {
                return Fail(context, ExitCodes.Usage, "usage", ex.Message + Environment.NewLine + command.Format("Usage: omac "));
            }
            catch (AdapterNotFoundException ex)
            {
                return Fail(context, ExitCodes.NotFound, "not_found", ex.Message);
            }
            catch (NeedsAdministratorException ex)
            {
                return Fail(context, ExitCodes.NeedsAdministrator, "access_denied", ex.Message);
            }
            catch (Exception ex) when (ex is TimeoutException || ex is OperationCanceledException)
            {
                return Fail(context, ExitCodes.Timeout, "timeout", ex.Message);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || AppError.IsNetworkFailure(ex))
            {
                return Fail(context, ExitCodes.NetworkError, "network_error", AppError.Describe(ex));
            }
            catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException || ex is System.Security.SecurityException || ex is FormatException || ex is DzmacException || ex is AppException || ex is InvalidDataException || ex is IOException
                || ex is UnauthorizedAccessException || ex is ArgumentException || ex is Win32Exception || ex is InvalidOperationException || ex is System.Management.ManagementException
                || ex is System.Runtime.InteropServices.COMException || ex is System.Reflection.TargetInvocationException)
            {
                Diagnostics.Warning("cli_command_failed", ex.Message, ("command", parsed.Verb));
                return Fail(context, ex is UnauthorizedAccessException ? ExitCodes.NeedsAdministrator : ExitCodes.Failed,
                    ex is UnauthorizedAccessException ? "access_denied" : "failed", AppError.Describe(ex));
            }
        }

        private static int Fail(CliContext context, int exitCode, string code, string message)
        {
            if (context.Json)
            {
                context.Out.WriteLine(CliContext.Serialize(CliContext.Error(code, message)));
            }
            else
            {
                context.Err.WriteLine(message);
            }

            return exitCode;
        }

        /// <summary>Re-runs the command in an elevated copy of this program (one UAC prompt) and relays its output.</summary>
        private static int RunElevated(string[] args, TextWriter output, TextWriter error)
        {
            using var context = new CliContext(new CommandArgs(args), output, error);
            var resultFile = Path.Combine(Path.GetTempPath(), "openmac-" + Guid.NewGuid().ToString("N") + ".txt");
            var arguments = string.Join(" ", args.Where(a => !string.Equals(a, "--elevate", StringComparison.OrdinalIgnoreCase)).Select(Quote))
                + " --result-file " + Quote(resultFile);
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule!.FileName, arguments)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
                process!.WaitForExit();
                if (!File.Exists(resultFile))
                {
                    return Fail(context, process.ExitCode == 0 ? ExitCodes.Failed : process.ExitCode, "failed",
                        "The elevated command did not report a result.");
                }

                var text = File.ReadAllText(resultFile, Encoding.UTF8);
                var newline = text.IndexOf('\n');
                if (newline < 1 || !int.TryParse(text.Substring(0, newline), out var count) || count < 0 || count > text.Length - newline - 1)
                    return Fail(context, ExitCodes.Failed, "failed", "Invalid elevated command result.");
                output.Write(text.Substring(newline + 1, count));
                error.Write(text.Substring(newline + 1 + count));
                return process.ExitCode;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return Fail(context, ExitCodes.NeedsAdministrator, "access_denied", "The administrator prompt was cancelled.");
            }
            finally
            {
                try
                {
                    File.Delete(resultFile);
                }
                catch (IOException)
                {
                }
            }
        }

        private static bool TempFolderIsLink()
        {
            try
            {
                return (File.GetAttributes(Path.GetTempPath()) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return true;
            }
        }

        internal static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                return arg;
            }

            var builder = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                builder.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                builder.Append(c);
            }

            builder.Append('\\', backslashes * 2).Append('"');
            return builder.ToString();
        }

        private static int Help(CliContext context)
        {
            if (context.Args.OptionalPositional(0) is { } verb)
            {
                if (!Commands.TryGetValue(verb, out var command))
                {
                    throw new UsageException($"Unknown command '{verb}'.");
                }

                PrintHelp(context, command.Format("Usage: omac "));
                return ExitCodes.Success;
            }

            PrintHelp(context, HelpText());
            return ExitCodes.Success;
        }

        private static void PrintHelp(CliContext c, string text)
        {
            var json = CliContext.Ok();
            json["help"] = text;
            c.Result(json, text);
        }

        internal static string HelpText()
        {
            var text = new StringBuilder();
            text.AppendLine($"OpenMAC {AppIdentity.VersionText} command line");
            text.AppendLine();
            text.AppendLine("Usage: omac <command> [arguments] [--json] [--quiet] [--dry-run] [--elevate]");
            text.AppendLine("A <connection> is its name (\"Wi-Fi\"), its number from 'omac list', a name prefix,");
            text.AppendLine("its GUID or a MAC address. Prefixes must identify one connection.");
            foreach (var (group, verbs) in Groups)
            {
                text.AppendLine();
                text.AppendLine(group + ":");
                foreach (var verb in verbs)
                {
                    text.AppendLine(Commands[verb].Format("  "));
                }
            }

            text.AppendLine();
            text.AppendLine("Options for every command:");
            text.AppendLine("  --json      Print one JSON object with \"ok\", \"code\" and the details.");
            text.AppendLine("  --quiet     Print nothing on success.");
            text.AppendLine("  --dry-run   Show what would change without changing it.");
            text.AppendLine("  --elevate   Ask for administrator rights (UAC) for this one command.");
            text.AppendLine();
            text.AppendLine("Exit codes: 0 success, 1 failed, 2 wrong arguments, 3 not found, 4 the adapter refused the address,");
            text.AppendLine("            5 administrator rights needed, 6 timed out, 7 network error.");
            text.AppendLine();
            text.AppendLine("TMAC-style options (-n <connection> -m <mac> -re, -r, -r02, -nr, -list ...) still work: see CLIHelp.txt.");
            return text.ToString().TrimEnd();
        }

        private static void Group(string name, params (string Verb, string Usage, string Summary, Func<CliContext, int> Run)[] commands)
        {
            foreach (var command in commands)
            {
                Commands[command.Verb] = new Command(command.Usage, command.Summary, command.Run);
            }

            Groups.Add((name, commands.Select(c => c.Verb).ToArray()));
        }

        /// <summary>Adds a command group; later features register their commands here.</summary>
        internal static void Register(string group, params (string Verb, string Usage, string Summary, Func<CliContext, int> Run)[] commands)
            => Group(group, commands);
    }
}
