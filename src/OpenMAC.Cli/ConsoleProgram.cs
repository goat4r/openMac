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
                if (args.Length == 0) return CommandRouter.Run(new[] { "help" });
                args[0] = "help";
                return CommandRouter.Run(args);
            }

            if (args[0] is "--version" or "-v")
            {
                args[0] = "version";
                return CommandRouter.Run(args);
            }

            if (string.Equals(args[0], "gui", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length != 1) return CommandRouter.Run(args);
                var gui = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OpenMAC.exe");
                try
                {
                    using var process = Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
                    return ExitCodes.Success;
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return ex.NativeErrorCode == 1223 ? ExitCodes.NeedsAdministrator : ExitCodes.Failed;
                }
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

            return CommandRouter.Run(args);
        }
    }
}
