using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace OpenMac.Setup
{
    internal static class Program
    {
        private const string PresetClass = "dzmac.TpfPreset";

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && (args[0] == "seed-create" || args[0] == "seed-remove"))
                {
                    FactoryPreset.Process(Registry.LocalMachine, args[1], args[0] == "seed-create");
                    return 0;
                }
                using var identity = WindowsIdentity.GetCurrent();
                if (identity.User == null || identity.IsSystem
                    || identity.User.IsWellKnown(WellKnownSidType.LocalServiceSid)
                    || identity.User.IsWellKnown(WellKnownSidType.NetworkServiceSid))
                {
                    // Services have no installing user's shell folders. A full removal can
                    // continue without personal link changes, just as for another user.
                    return args.FirstOrDefault() == "personal-links" && (args.Length != 7 || args[3].Length != 0)
                        ? 1 : 0;
                }

                if (args.Length == 7 && args[0] == "personal-links")
                    return PersonalShortcuts.Run(args) ? 0 : 1;
                if (args.Length != 1) return 0;
                if (ClearOwnedAssociation(Registry.CurrentUser, args[0]))
                {
                    SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                }
                return 0;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException
                                      || e is ArgumentException || e is NotSupportedException || e is COMException
                                      || e is System.Reflection.TargetInvocationException)
            {
                return 1;
            }
        }

        internal static bool ClearOwnedAssociation(RegistryKey user, string executable)
        {
            var path = Path.GetFullPath(executable);
            if (!string.Equals(executable, path, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetFileName(path), "OpenMAC.exe", StringComparison.OrdinalIgnoreCase)
                || !WasRemoved(path))
            {
                return false;
            }

            using var choice = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.tpf\UserChoice");
            if (choice != null) return false;

            using var classes = user.OpenSubKey(@"Software\Classes");
            using var extension = classes?.OpenSubKey(".tpf", writable: true);
            using var type = classes?.OpenSubKey(PresetClass, writable: true);
            using var icon = type?.OpenSubKey("DefaultIcon", writable: true);
            using var shell = type?.OpenSubKey("shell");
            using var open = shell?.OpenSubKey("open");
            using var command = open?.OpenSubKey("command", writable: true);
            var expectedCommand = "\"" + path + "\" -o \"%1\"";
            var expectedIcon = "\"" + path + "\",0";

            // A custom verb, icon, class field, or reassigned extension can belong to another program.
            if (extension == null || type == null || icon == null || shell == null || open == null || command == null
                || !Matches(extension, PresetClass) || !Matches(type, "Preset File")
                || !Matches(icon, expectedIcon) || !Matches(command, expectedCommand)
                || type.ValueCount != 1 || !HasChildren(type, "DefaultIcon", "shell")
                || shell.ValueCount != 0 || !HasChildren(shell, "open")
                || open.ValueCount != 0 || !HasChildren(open, "command")
                || icon.ValueCount != 1 || icon.SubKeyCount != 0
                || command.ValueCount != 1 || command.SubKeyCount != 0)
            {
                return false;
            }

            // Clear only these four values. Preserve other extension metadata and never delete a subtree.
            if (!Matches(extension, PresetClass)) return false;
            extension.DeleteValue("", false);
            if (Matches(command, expectedCommand)) command.DeleteValue("", false);
            if (Matches(icon, expectedIcon)) icon.DeleteValue("", false);
            if (Matches(type, "Preset File")) type.DeleteValue("", false);
            return true;
        }

        private static bool WasRemoved(string path)
        {
            try { File.GetAttributes(path); return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }

        private static bool HasChildren(RegistryKey key, params string[] expected)
        {
            var names = key.GetSubKeyNames();
            return names.Length == expected.Length && expected.All(name => names.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        private static bool Matches(RegistryKey key, string value) =>
            key.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string actual
            && string.Equals(actual, value, StringComparison.OrdinalIgnoreCase)
            && key.GetValueKind("") == RegistryValueKind.String;

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
    }
}
