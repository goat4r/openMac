using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace OpenMac.Setup
{
    internal static class Program
    {
        private const string PresetClass = "dzmac.TpfPreset";
        private const string ShortcutOwners = @"Software\OpenMAC\Setup\PersonalShortcutOwners";
        private const string ShortcutOwnerSid = "InstallerSID";
        private static readonly SecurityIdentifier SystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier AdministratorsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        // A deployment service may remove the app while another user is signed in.
        // Only inspect loaded user hives. Never mount profiles or remove a portable copy's command.
        private static void RemoveLoadedStartup(string directory)
        {
            foreach (var name in Registry.Users.GetSubKeyNames())
            {
                if (!name.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("S-1-12-1-", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var sid = new SecurityIdentifier(name);
                    if (!string.Equals(sid.Value, name, StringComparison.OrdinalIgnoreCase)) continue;
                    using var profile = Registry.Users.OpenSubKey(name);
                    if (profile != null) Dzmac.Core.DesktopStartup.RemoveOwned(profile, directory);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException ||
                    ex is UnauthorizedAccessException || ex is SecurityException)
                {
                    // Skip non-profile keys, inaccessible hives and users who signed out during cleanup.
                }
            }
        }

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
                if (args.Length == 2 && args[0] == "remove-loaded-startup")
                {
                    if (!identity.IsSystem || !Path.IsPathRooted(args[1]) ||
                        !string.Equals(Path.GetFileName(args[1]), "OpenMAC.exe", StringComparison.OrdinalIgnoreCase))
                        return 1;
                    RemoveLoadedStartup(Path.GetDirectoryName(args[1])!);
                    return 0;
                }
                if (args.Length == 3 && args[0] is "remember-shortcut-owner" or "retire-shortcut-owner")
                {
                    if (!Guid.TryParseExact(args[1], "B", out var product) || product == Guid.Empty)
                        return 1;
                    var caller = new SecurityIdentifier(args[2]);
                    if (!identity.IsSystem)
                        return 1;
                    if (args[0] == "remember-shortcut-owner")
                        return RememberShortcutOwner(product, caller) ? 0 : 1;
                    return RetireShortcutOwner(product, caller) ? 0 : 1;
                }

                if (identity.User == null || identity.IsSystem
                    || identity.User.IsWellKnown(WellKnownSidType.LocalServiceSid)
                    || identity.User.IsWellKnown(WellKnownSidType.NetworkServiceSid))
                {
                    // Services have no installing user's shell folders. A full removal can
                    // continue without personal link changes, just as for another user.
                    return args.FirstOrDefault() == "personal-links" && (args.Length is not (7 or 8) || args[3].Length != 0)
                        ? 1 : 0;
                }

                if (args.Length == 4 && args[0] == "capture-legacy-shortcut")
                {
                    if (!Guid.TryParseExact(args[1], "B", out var product) || product == Guid.Empty
                        || !identity.User.Equals(new SecurityIdentifier(args[2]))) return 1;

                    PersonalShortcuts.CaptureLegacyMigration(product, identity.User, args[3]);
                    return 0;
                }
                if (args.Length == 3 && args[0] == "discard-legacy-shortcut")
                {
                    if (!Guid.TryParseExact(args[1], "B", out var product) || product == Guid.Empty
                        || !identity.User.Equals(new SecurityIdentifier(args[2]))) return 1;

                    PersonalShortcuts.DiscardLegacyMigration(product);
                    return 0;
                }
                if (args.Length is 7 or 8 && args[0] == "personal-links")
                    return PersonalShortcuts.Run(args) ? 0 : 1;
                if (args.Length != 1) return 0;
                if (Path.IsPathRooted(args[0]) && string.Equals(Path.GetFileName(args[0]), "OpenMAC.exe", StringComparison.OrdinalIgnoreCase))
                    Dzmac.Core.DesktopStartup.RemoveOwned(Path.GetDirectoryName(args[0])!);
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

        private static bool RememberShortcutOwner(Guid product, SecurityIdentifier owner)
        {
            if (owner.IsWellKnown(WellKnownSidType.LocalSystemSid)
                || owner.IsWellKnown(WellKnownSidType.LocalServiceSid)
                || owner.IsWellKnown(WellKnownSidType.NetworkServiceSid))
                return false;

            var security = new RegistrySecurity();
            security.SetOwner(SystemSid);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new RegistryAccessRule(SystemSid, RegistryRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new RegistryAccessRule(AdministratorsSid, RegistryRights.FullControl, AccessControlType.Allow));
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var receipt = machine.CreateSubKey($@"{ShortcutOwners}\{product:B}", RegistryKeyPermissionCheck.ReadWriteSubTree,
                RegistryOptions.None, security);
            if (receipt == null || !IsProtectedOwnerReceipt(receipt)) return false;
            if (receipt.GetValue(ShortcutOwnerSid, null, RegistryValueOptions.DoNotExpandEnvironmentNames) == null)
            {
                receipt.SetValue(ShortcutOwnerSid, owner.Value, RegistryValueKind.String);
                MachineShortcutReceipt.Remember(receipt, product, owner);
            }
            return true;
        }

        private static bool RetireShortcutOwner(Guid product, SecurityIdentifier caller)
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var owners = machine.OpenSubKey(ShortcutOwners, writable: true);
            if (owners == null) return true;
            var name = product.ToString("B");
            bool removeReceipt = false;
            try
            {
                using var receipt = owners.OpenSubKey(name, writable: true);
                if (receipt == null) return true;
                if (!IsProtectedOwnerReceipt(receipt)) return false;
                if (receipt.GetValue(ShortcutOwnerSid, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string ownerValue
                    || receipt.GetValueKind(ShortcutOwnerSid) != RegistryValueKind.String)
                    return true;

                try
                {
                    var owner = new SecurityIdentifier(ownerValue);
                    // The same-user shortcut action already worked with this user's receipts.
                    if (!owner.Equals(caller)) MachineShortcutReceipt.Remove(receipt, owner);
                    return true;
                }
                finally
                {
                    MachineShortcutReceipt.Forget(receipt);
                    receipt.DeleteValue(ShortcutOwnerSid, false);
                    removeReceipt = receipt.ValueCount == 0 && receipt.SubKeyCount == 0;
                }
            }
            finally
            {
                if (removeReceipt) owners.DeleteSubKey(name, false);
            }
        }

        private static bool IsProtectedOwnerReceipt(RegistryKey receipt)
        {
            var security = receipt.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            return security.AreAccessRulesProtected && SystemSid.Equals(security.GetOwner(typeof(SecurityIdentifier)))
                && security.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<RegistryAccessRule>()
                    .All(rule => rule.AccessControlType != AccessControlType.Allow || SystemSid.Equals(rule.IdentityReference)
                        || AdministratorsSid.Equals(rule.IdentityReference));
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
