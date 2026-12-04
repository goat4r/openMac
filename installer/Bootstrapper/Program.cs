using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace OpenMac.Setup
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 1 && (args[0].Equals("/?", StringComparison.Ordinal) || args[0].Equals("/help", StringComparison.OrdinalIgnoreCase)))
            {
                Console.WriteLine(@"OpenMAC Setup
OpenMAC.Setup.exe
OpenMAC.Setup.exe /default
OpenMAC.Setup.exe [/desktop] [/startmenu] [/programmenu] [/allusers] [/path ""installation_directory""]

No arguments opens the setup wizard.
Use /default for unattended setup with all three shortcuts for all users.
Select /desktop, /startmenu or /programmenu for individual shortcuts.
Use /allusers for shared shortcuts. Otherwise, shortcuts belong to the current user.
Omit /path to use the normal OpenMAC installation directory.");
                return 0;
            }

            try
            {
                var options = SetupOptions.Parse(args);
                return RunInstaller(options);
            }
            catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode == 1223)
            {
                return 1602;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is IOException
                || exception is NotSupportedException || exception is UnauthorizedAccessException
                || exception is InvalidOperationException || exception is System.ComponentModel.Win32Exception)
            {
                Console.Error.WriteLine(exception.Message);
                return 1;
            }
        }

        private static int RunInstaller(SetupOptions options)
        {
            var tempDirectory = Path.Combine(Path.GetTempPath(), "OpenMAC.Setup." + Guid.NewGuid().ToString("N"));
            var package = Path.Combine(tempDirectory, "OpenMAC.msi");
            Directory.CreateDirectory(tempDirectory);
            try
            {
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenMAC.Installer.msi")
                    ?? throw new InvalidOperationException("The OpenMAC installer is missing its Windows Installer package."))
                using (var target = new FileStream(package, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(target);
                }

                using var packageLock = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var process = Process.Start(new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "msiexec.exe"), options.BuildInstallerArguments(package))
                {
                    UseShellExecute = true,
                    Verb = "runas",
                }) ?? throw new InvalidOperationException("Windows Installer could not start.");

                process.WaitForExit();
                return process.ExitCode;
            }
            finally
            {
                try
                {
                    File.Delete(package);
                    Directory.Delete(tempDirectory);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Could not remove the temporary OpenMAC setup files: {exception.Message}");
                }
            }
        }
    }

    internal sealed class SetupOptions
    {
        private SetupOptions(bool interactive, bool allUsers, string? installPath, IReadOnlyList<string> features)
        {
            Interactive = interactive;
            AllUsers = allUsers;
            InstallPath = installPath;
            Features = features;
        }

        public bool Interactive { get; }
        public bool AllUsers { get; }
        public string? InstallPath { get; }
        public IReadOnlyList<string> Features { get; }

        public static SetupOptions Parse(IReadOnlyList<string> arguments)
        {
            if (arguments.Count == 0)
            {
                return new SetupOptions(interactive: true, allUsers: false, null, new[] { "Main", "ProgramsLink" });
            }
            var switches = ExpandSwitches(arguments);
            if (switches.Count == 1 && switches[0].Equals("/default", StringComparison.OrdinalIgnoreCase))
            {
                return new SetupOptions(interactive: false, allUsers: true, null,
                    new[] { "Main", "DesktopLink", "StartLink", "ProgramsLink" });
            }

            var desktop = false;
            var startMenu = false;
            var programMenu = false;
            string? path = null;
            var allUsers = false;
            for (var index = 0; index < switches.Count; index++)
            {
                var option = switches[index];
                switch (option.ToLowerInvariant())
                {
                    case "/default":
                        throw new ArgumentException("Use /default by itself.");
                    case "/path":
                        if (++index >= switches.Count || string.IsNullOrWhiteSpace(switches[index])
                            || switches[index].StartsWith("/", StringComparison.Ordinal))
                        {
                            throw new ArgumentException("Provide an installation directory after /path.");
                        }
                        var destination = switches[index];
                        // The original reads through the next switch, including spaces in an unquoted path.
                        while (index + 1 < switches.Count && !switches[index + 1].StartsWith("/", StringComparison.Ordinal))
                        {
                            destination += " " + switches[++index];
                        }
                        if (destination.IndexOf('"') >= 0)
                        {
                            throw new ArgumentException("The installation directory contains an invalid quotation mark.");
                        }
                        path = Path.GetFullPath(destination);
                        break;
                    case "/allusers":
                        allUsers = true;
                        break;
                    case "/desktop":
                        desktop = true;
                        break;
                    case "/startmenu":
                        startMenu = true;
                        break;
                    case "/programmenu":
                        programMenu = true;
                        break;
                    default:
                        throw new ArgumentException($"Unknown setup option '{option}'. Use /? for help.");
                }
            }

            var features = new List<string> { "Main" };
            if (desktop) features.Add("DesktopLink");
            if (startMenu) features.Add("StartLink");
            if (programMenu) features.Add("ProgramsLink");

            return new SetupOptions(interactive: false, allUsers, path, features);
        }

        private static List<string> ExpandSwitches(IReadOnlyList<string> arguments)
        {
            var tokens = new List<string>(arguments.Count);
            foreach (var argument in arguments)
            {
                if (argument.StartsWith("/", StringComparison.Ordinal) && argument.IndexOf('/', 1) > 0)
                {
                    foreach (var name in argument.Substring(1).Split('/')) tokens.Add("/" + name);
                }
                else
                {
                    tokens.Add(argument);
                }
            }
            return tokens;
        }

        public string BuildInstallerArguments(string package)
        {
            var command = $"/i {QuotePath(package)}";
            if (!Interactive)
            {
                command += $" /qn /norestart ADDLOCAL={string.Join(",", Features)}";
            }
            if (InstallPath is { } path)
            {
                command += $" INSTALLFOLDER={QuotePath(path)}";
            }
            command += BuildShortcutArgument("OPENMAC_DESKTOP", AllUsers
                ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory);
            command += BuildShortcutArgument("OPENMAC_STARTMENU", AllUsers
                ? Environment.SpecialFolder.CommonStartMenu : Environment.SpecialFolder.StartMenu);
            command += BuildShortcutArgument("OPENMAC_PROGRAMS", AllUsers
                ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs);
            return command;
        }

        private static string BuildShortcutArgument(string property, Environment.SpecialFolder folder)
        {
            var path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(path) || path.IndexOf('"') >= 0)
            {
                throw new InvalidOperationException($"Windows could not resolve the shortcut folder for {folder}.");
            }
            return $" {property}={QuotePath(path)}";
        }

        private static string QuotePath(string path) => "\"" + Regex.Replace(path, @"(\\+)$", "$1$1") + "\"";
    }
}
