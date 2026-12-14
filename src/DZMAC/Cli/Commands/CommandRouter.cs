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
    ///     The verb command line (<c>omac list</c>, <c>omac random Wi-Fi</c>, ...). Every action of the main window is
    ///     available here, with --json output and documented exit codes. TMAC-style options (-n, -m, -r ...) are still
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
            public string Summary { get; }
            public Func<CliContext, int> Run { get; }
        }

        private static readonly Dictionary<string, Command> Commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<(string Group, string[] Verbs)> Groups = new List<(string, string[])>();

        static CommandRouter()
        {
            Group("Adapters and MAC addresses",
                ("list", "list [--physical]", "List network connections with their current and factory MAC addresses.", AdapterCommands.List),
                ("show", "show <connection>", "Show one connection: addresses, IP settings and whether MAC changes work.", AdapterCommands.Show),
                ("set", "set <connection> <mac> [--no-restart] [--temporary] [--prefix-retry]", "Change the MAC address and check that the adapter uses it.", AdapterCommands.Set),
                ("random", "random <connection> [--mode laa|vendor|keep-vendor|brand:<name>] [--02]", "Change to a random MAC address.", AdapterCommands.Random),
                ("restore", "restore <connection> [--no-restart]", "Go back to the factory MAC address.", AdapterCommands.Restore),
                ("restore-all", "restore-all [--no-restart]", "Restore every connection whose MAC address was changed.", AdapterCommands.RestoreAll),
                ("enable", "enable <connection>", "Enable a network adapter.", c => AdapterCommands.SetEnabled(c, true)),
                ("disable", "disable <connection>", "Disable a network adapter.", c => AdapterCommands.SetEnabled(c, false)),
                ("restart", "restart <connection>", "Disable and enable a network adapter.", AdapterCommands.Restart));
            Group("History",
                ("history", "history [--count <n>] | history clear", "Show (or clear) the list of MAC address changes.", MiscCommands.History));
            Group("Other",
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
            if (resultFile is not null)
            {
                // The elevated copy started by --elevate writes its output to a file the caller prints.
                using var capture = new StringWriter();
                var code = RunParsed(parsed, capture, capture);
                File.WriteAllText(resultFile, code.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + capture, new UTF8Encoding(false));
                return code;
            }

            if (parsed.Has("elevate") && !CliContext.IsElevated)
            {
                return RunElevated(args, output, error);
            }

            return RunParsed(parsed, output, error);
        }

        private static int RunParsed(CommandArgs parsed, TextWriter output, TextWriter error)
        {
            if (!Commands.TryGetValue(parsed.Verb, out var command))
            {
                error.WriteLine($"Unknown command '{parsed.Verb}'. Run 'omac help' for the list of commands.");
                return ExitCodes.Usage;
            }

            using var context = new CliContext(parsed, output, error);
            if (parsed.Has("help") && parsed.Verb != "help")
            {
                output.WriteLine("Usage: omac " + command.Usage);
                output.WriteLine(command.Summary);
                return ExitCodes.Success;
            }

            try
            {
                var code = command.Run(context);
                foreach (var unknown in parsed.UnknownOptions)
                {
                    error.WriteLine($"Warning: --{unknown} is not an option of '{parsed.Verb}' and was ignored.");
                }

                return code;
            }
            catch (UsageException ex)
            {
                return Fail(context, ExitCodes.Usage, "usage", ex.Message + Environment.NewLine + "Usage: omac " + command.Usage);
            }
            catch (AdapterNotFoundException ex)
            {
                return Fail(context, ExitCodes.NotFound, "not_found", ex.Message);
            }
            catch (NeedsAdministratorException ex)
            {
                return Fail(context, ExitCodes.NeedsAdministrator, "access_denied", ex.Message);
            }
            catch (Exception ex) when (AppError.IsNetworkFailure(ex))
            {
                return Fail(context, ExitCodes.NetworkError, "network_error", AppError.Describe(ex));
            }
            catch (Exception ex) when (ex is DzmacException || ex is AppException || ex is InvalidDataException || ex is IOException
                || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is System.Management.ManagementException)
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
                    error.WriteLine("The elevated command did not report a result.");
                    return process.ExitCode == 0 ? ExitCodes.Failed : process.ExitCode;
                }

                var text = File.ReadAllText(resultFile, Encoding.UTF8);
                var newline = text.IndexOf('\n');
                output.Write(newline >= 0 ? text.Substring(newline + 1) : string.Empty);
                return process.ExitCode;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                error.WriteLine("The administrator prompt was cancelled.");
                return ExitCodes.NeedsAdministrator;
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

                context.Out.WriteLine("Usage: omac " + command.Usage);
                context.Out.WriteLine(command.Summary);
                return ExitCodes.Success;
            }

            context.Out.WriteLine(HelpText());
            return ExitCodes.Success;
        }

        internal static string HelpText()
        {
            var text = new StringBuilder();
            text.AppendLine($"OpenMAC {AppIdentity.VersionText} command line");
            text.AppendLine();
            text.AppendLine("Usage: omac <command> [arguments] [--json] [--quiet] [--dry-run] [--elevate]");
            text.AppendLine("A <connection> is its name (\"Wi-Fi\"), its number from 'omac list', a unique start of the name, its GUID or a MAC address.");
            foreach (var (group, verbs) in Groups)
            {
                text.AppendLine();
                text.AppendLine(group + ":");
                foreach (var verb in verbs)
                {
                    text.AppendLine("  " + Commands[verb].Usage);
                    text.AppendLine("      " + Commands[verb].Summary);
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
