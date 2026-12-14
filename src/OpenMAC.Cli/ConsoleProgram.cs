using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Dzmac.Cli;
using Dzmac.Cli.Commands;
using Dzmac.Core;

namespace Dzmac
{
    /// <summary>
    ///     omac.exe: OpenMAC's console command line. Verb commands (<c>omac list</c>) go to <see cref="CommandRouter"/>;
    ///     TMAC-style options (<c>omac -n Wi-Fi -r02 -re</c>) go to <see cref="CliHandler"/>; <c>omac gui</c> opens
    ///     OpenMAC.exe. It never shows a window of its own, so scripts can wait for it and read its exit code.
    /// </summary>
    internal static class ConsoleProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            ConfigReader.Current.ValidateAndWarn();
            if (args.Length == 0 || args[0] is "-h" or "/?" or "--help" or "-help" or "-?")
            {
                Console.WriteLine(CommandRouter.HelpText());
                return ExitCodes.Success;
            }

            if (args[0] is "--version" or "-v")
            {
                return CommandRouter.Run(new[] { "version" });
            }

            if (string.Equals(args[0], "gui", StringComparison.OrdinalIgnoreCase))
            {
                var gui = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OpenMAC.exe");
                using var process = Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
                return ExitCodes.Success;
            }

            Diagnostics.Info("application_start", ("host", "omac"));
            if (CommandRouter.IsCommand(args[0]))
            {
                return CommandRouter.Run(args);
            }

            if (args[0].StartsWith("-", StringComparison.Ordinal))
            {
                return CliHandler.Run(args);
            }

            Console.Error.WriteLine($"Unknown command '{args[0]}'. Run 'omac help' for the list of commands.");
            return ExitCodes.Usage;
        }
    }
}
