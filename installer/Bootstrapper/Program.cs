using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace OpenMac.Setup
{
    internal static class Program
    {
        private const int AttachParentProcess = -1;
        private const uint MessageBoxErrorIcon = 0x10;
        private const string ElevatedWizardSwitch = "--openmac-elevated-wizard";

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(int processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr owner, string message, string caption, uint type);

        [STAThread]
        private static int Main(string[] args)
        {
            var elevatedWizard = args.Length == 4 && args[0] == ElevatedWizardSwitch;
            // Explorer launches the wizard without a console. Command-line callers can keep
            // their existing console, and redirected handles remain available to Console.
            if (args.Length != 0 && !elevatedWizard)
            {
                AttachConsole(AttachParentProcess);
            }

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
                if (elevatedWizard)
                {
                    if (!IsAdministrator())
                    {
                        throw new UnauthorizedAccessException("The OpenMAC setup wizard requires administrator privileges.");
                    }
                    return RunInstaller(SetupOptions.Parse(Array.Empty<string>()), new[] { args[1], args[2], args[3] });
                }

                var options = SetupOptions.Parse(args);
                return options.Interactive && !IsAdministrator()
                    ? RunElevatedWizard(options)
                    : RunInstaller(options);
            }
            catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode == 1223)
            {
                return 1602;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is IOException
                || exception is NotSupportedException || exception is UnauthorizedAccessException
                || exception is InvalidOperationException || exception is System.ComponentModel.Win32Exception)
            {
                if (args.Length == 0 || elevatedWizard)
                {
                    MessageBox(IntPtr.Zero, exception.Message, "OpenMAC Setup", MessageBoxErrorIcon);
                }
                else
                {
                    Console.Error.WriteLine(exception.Message);
                }
                return 1;
            }
        }

        private static bool IsAdministrator()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static int RunElevatedWizard(SetupOptions options)
        {
            // Setup can be authorized with another account. Keep the shortcut
            // destinations from the person who launched the wizard.
            var folders = Array.ConvertAll(options.GetShortcutFolders(), SetupOptions.QuoteShortcutPath);
            using var process = Process.Start(new ProcessStartInfo(
                Assembly.GetExecutingAssembly().Location, ElevatedWizardSwitch + " " + string.Join(" ", folders))
            {
                UseShellExecute = true,
                Verb = "runas",
            }) ?? throw new InvalidOperationException("The OpenMAC setup wizard could not start.");
            process.WaitForExit();
            return process.ExitCode;
        }

        private static int RunInstaller(SetupOptions options, string[]? shortcutFolders = null)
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
                if (options.Interactive)
                {
                    return WindowsInstallerUi.Install(package, options.BuildInstallerProperties(shortcutFolders));
                }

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
            return command + " " + BuildInstallerProperties();
        }

        internal string BuildInstallerProperties(string[]? shortcutFolders = null)
        {
            var properties = new List<string>();
            if (InstallPath is { } path)
            {
                properties.Add($"INSTALLFOLDER={QuotePath(path)}");
            }
            var folders = shortcutFolders ?? GetShortcutFolders();
            properties.Add($"OPENMAC_DESKTOP={QuoteShortcutPath(folders[0])}");
            properties.Add($"OPENMAC_STARTMENU={QuoteShortcutPath(folders[1])}");
            properties.Add($"OPENMAC_PROGRAMS={QuoteShortcutPath(folders[2])}");
            return string.Join(" ", properties);
        }

        internal string[] GetShortcutFolders() => new[]
        {
            GetShortcutFolder(AllUsers ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory),
            GetShortcutFolder(AllUsers ? Environment.SpecialFolder.CommonStartMenu : Environment.SpecialFolder.StartMenu),
            GetShortcutFolder(AllUsers ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs),
        };

        private static string GetShortcutFolder(Environment.SpecialFolder folder) =>
            Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

        internal static string QuoteShortcutPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOf('"') >= 0)
            {
                throw new InvalidOperationException("Windows could not resolve a shortcut folder for the selected scope.");
            }
            return QuotePath(path);
        }

        private static string QuotePath(string path) => "\"" + Regex.Replace(path, @"(\\+)$", "$1$1") + "\"";
    }
}
