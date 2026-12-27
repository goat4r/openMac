using System;
using System.IO;
using Microsoft.Win32;

namespace Dzmac.Core
{
    // Per-user sign-in preference. Launch the existing console's GUI command so Windows
    // can ask for consent normally. No elevated scheduled task or agent is needed.
    internal static class DesktopStartup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Entry = "OpenMAC Desktop";
        private static string DirectoryPath => AppDomain.CurrentDomain.BaseDirectory;

        internal static string Command(string directory) => "\"" + Path.Combine(directory, "omac.exe") + "\" gui";

        internal static bool Owns(object? value, string directory) =>
            string.Equals(value as string, Command(directory), StringComparison.OrdinalIgnoreCase);

        internal static bool Enabled
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return Owns(key?.GetValue(Entry, null, RegistryValueOptions.DoNotExpandEnvironmentNames), DirectoryPath);
            }
        }

        internal static void Set(bool enable)
        {
            if (!enable)
            {
                RemoveOwned(DirectoryPath);
                return;
            }

            var command = Command(DirectoryPath);
            if (command.Length >= 260) throw new IOException("The OpenMAC folder path is too long for Windows startup.");
            if (!File.Exists(Path.Combine(DirectoryPath, "omac.exe")) || !File.Exists(Path.Combine(DirectoryPath, "OpenMAC.exe")))
                throw new FileNotFoundException("Keep omac.exe and OpenMAC.exe together to use Start with Windows.");

            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var existing = key.GetValue(Entry, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (existing != null && !Owns(existing, DirectoryPath))
                throw new IOException("Another startup command already uses OpenMAC Desktop. Disable the existing entry first.");
            key.SetValue(Entry, command, RegistryValueKind.String);
        }

        internal static void RemoveOwned(string directory)
            => RemoveOwned(Registry.CurrentUser, directory);

        internal static void RemoveOwned(RegistryKey profile, string directory)
        {
            using var key = profile.OpenSubKey(RunKey, writable: true);
            if (key != null && Owns(key.GetValue(Entry, null, RegistryValueOptions.DoNotExpandEnvironmentNames), directory))
                key.DeleteValue(Entry, throwOnMissingValue: false);
        }
    }
}
