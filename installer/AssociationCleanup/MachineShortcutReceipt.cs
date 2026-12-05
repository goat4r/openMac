using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OpenMac.Setup
{
    internal static class MachineShortcutReceipt
    {
        private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
        private const string UserReceipt = @"Software\OpenMAC\Setup\PersonalShortcuts";
        private const string MachineDestinations = @"Software\OpenMAC\Setup\perMachine";
        private const string UserShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        private const string ShellFolderCache = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";
        private const string ProfileValue = "MachineShortcutProfile";
        private const string GroupValue = "MachineShortcutGroup";
        private const string LinkPrefix = "MachineShortcut-";
        private const string RedirectedDesktopValue = "MachineShortcutRedirectedDesktop";
        private const string DesktopLink = "OpenMAC.lnk";
        private const string DesktopCreationProof = "D-OpenMAC.lnk";
        private const string AppData = @"AppData\Roaming";
        private const string StartMenu = AppData + @"\Microsoft\Windows\Start Menu";
        private const string Programs = StartMenu + @"\Programs";
        private const string Group = "OpenMAC";
        private static readonly SecurityIdentifier TrustedInstaller =
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        private static readonly (string Receipt, string Directory, string File)[] Links =
        {
            ("D-OpenMAC.lnk", "Desktop", "OpenMAC.lnk"),
            ("S-OpenMAC.lnk", StartMenu, "OpenMAC.lnk"),
            ("P-OpenMAC.lnk", Programs + @"\OpenMAC", "OpenMAC.lnk"),
            ("P-Help.lnk", Programs + @"\OpenMAC", "Help.lnk"),
            ("P-Read Me.lnk", Programs + @"\OpenMAC", "Read Me.lnk"),
            ("P-License.lnk", Programs + @"\OpenMAC", "License.lnk"),
            ("P-Uninstall OpenMAC.lnk", Programs + @"\OpenMAC", "Uninstall OpenMAC.lnk"),
        };

        internal static void Remember(RegistryKey protectedReceipt, Guid product, SecurityIdentifier owner)
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!identity.IsSystem || ReadString(protectedReceipt, ProfileValue) != null) return;
            var profile = GetLocalProfile(owner);
            if (profile == null) return;

            using var hive = Registry.Users.OpenSubKey(owner.Value);
            using var original = hive?.OpenSubKey($@"{UserReceipt}\{product:B}");
            if (hive == null || original == null) return;

            bool desktop = MayBeDefaultFolder(hive, "Desktop", "Desktop", profile);
            bool appData = MayBeDefaultFolder(hive, "AppData", AppData, profile);
            bool start = appData && MayBeDefaultFolder(hive, "Start Menu", StartMenu, profile);
            bool programs = start && MayBeDefaultFolder(hive, "Programs", Programs, profile);

            // The user hive can veto adoption or name its normal creation digest only.
            // It never supplies a destination, identity, or authorization to delete.
            protectedReceipt.SetValue(ProfileValue, profile, RegistryValueKind.String);
            foreach (var link in Links)
            {
                bool approved = link.Receipt[0] == 'D' ? desktop : link.Receipt[0] == 'S' ? start : programs;
                if (!approved) continue;
                var proof = ReadString(original, link.Receipt);
                if (proof == null || proof.Length != 44) continue;

                var fingerprint = Inspect(profile, link.Directory, link.File, owner, directory: false, expected: null,
                    creationDigest: proof);
                if (fingerprint != null)
                    protectedReceipt.SetValue(LinkPrefix + link.Receipt, fingerprint, RegistryValueKind.String);
            }

            if (!desktop && ReadString(original, DesktopCreationProof) is string desktopDigest && desktopDigest.Length == 44)
            {
                var path = ReadRedirectedDesktop(hive, profile);
                if (path != null)
                {
                    var fingerprint = InspectPinnedPath(path, string.Empty, DesktopLink, owner, directory: false,
                        expected: null, creationDigest: desktopDigest, redirected: true);
                    if (fingerprint != null)
                        protectedReceipt.SetValue(RedirectedDesktopValue, new[] { path, fingerprint }, RegistryValueKind.MultiString);
                }
            }

            if (programs && string.Equals(ReadString(original, "OwnsGroup"), Path.Combine(profile, Programs, Group),
                    StringComparison.OrdinalIgnoreCase))
            {
                var fingerprint = Inspect(profile, Programs, Group, owner, directory: true, expected: null,
                    creationDigest: null);
                if (fingerprint != null)
                    protectedReceipt.SetValue(GroupValue, fingerprint, RegistryValueKind.String);
            }
        }

        internal static void Remove(RegistryKey protectedReceipt, SecurityIdentifier owner)
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!identity.IsSystem) return;
            var profile = GetLocalProfile(owner);
            if (profile == null || !string.Equals(profile, ReadString(protectedReceipt, ProfileValue),
                    StringComparison.OrdinalIgnoreCase)) return;

            foreach (var link in Links)
            {
                var fingerprint = ReadString(protectedReceipt, LinkPrefix + link.Receipt);
                if (fingerprint != null)
                    Inspect(profile, link.Directory, link.File, owner, directory: false, expected: fingerprint,
                        creationDigest: null);
            }

            var groupFingerprint = ReadString(protectedReceipt, GroupValue);
            if (groupFingerprint != null)
                Inspect(profile, Programs, Group, owner, directory: true, expected: groupFingerprint, creationDigest: null);

            if (protectedReceipt.GetValue(RedirectedDesktopValue) is string[] record && record.Length == 2 &&
                protectedReceipt.GetValueKind(RedirectedDesktopValue) == RegistryValueKind.MultiString &&
                FixedLocalPath(record[0]) is string redirected)
            {
                InspectPinnedPath(redirected, string.Empty, DesktopLink, owner, directory: false, expected: record[1],
                    creationDigest: null, redirected: true);
            }
        }

        internal static void Forget(RegistryKey protectedReceipt)
        {
            foreach (var link in Links) protectedReceipt.DeleteValue(LinkPrefix + link.Receipt, false);
            protectedReceipt.DeleteValue(GroupValue, false);
            protectedReceipt.DeleteValue(ProfileValue, false);
            protectedReceipt.DeleteValue(RedirectedDesktopValue, false);
        }

        private static string? GetLocalProfile(SecurityIdentifier owner)
        {
            if (!owner.IsAccountSid()) return null;
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var registration = machine.OpenSubKey($@"{ProfileList}\{owner.Value}");
            if (registration == null || !IsAdminOwned(registration)) return null;
            var configured = registration.GetValue("ProfileImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (string.IsNullOrEmpty(configured)) return null;

            return FixedLocalPath(Environment.ExpandEnvironmentVariables(configured));
        }

        private static string? FixedLocalPath(string configured)
        {
            var path = configured.TrimEnd('\\');
            if (path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                !((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) ||
                path.Substring(3).Split('\\').Any(component => component.Length == 0 || component.EndsWith(".", StringComparison.Ordinal)
                    || component.EndsWith(" ", StringComparison.Ordinal) || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                return null;
            try
            {
                return string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) &&
                    GetDriveType(path.Substring(0, 3)) == 3 ? path : null;
            }
            catch (Exception e) when (e is ArgumentException || e is IOException || e is NotSupportedException)
            {
                return null;
            }
        }

        private static bool IsAdminOwned(RegistryKey key)
        {
            var security = key.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            const RegistryRights write = RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.ChangePermissions
                | RegistryRights.TakeOwnership | RegistryRights.Delete | (RegistryRights)0x50000000;
            return IsAdmin(security.GetOwner(typeof(SecurityIdentifier))) &&
                security.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<RegistryAccessRule>()
                    .All(rule => rule.AccessControlType != AccessControlType.Allow || (rule.RegistryRights & write) == 0
                        || (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0
                        || IsAdmin(rule.IdentityReference));

            bool IsAdmin(IdentityReference identity) => identity is SecurityIdentifier sid &&
                (sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
                    || TrustedInstaller.Equals(sid));
        }

        private static bool MayBeDefaultFolder(RegistryKey ownerHive, string name, string relative, string profile)
        {
            using var settings = ownerHive.OpenSubKey(UserShellFolders);
            using var cache = ownerHive.OpenSubKey(ShellFolderCache);
            var expected = Path.Combine(profile, relative);
            return IsDefault(settings) && IsDefault(cache);

            bool IsDefault(RegistryKey? key)
            {
                var value = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value == null) return true;
                if (value is not string path) return false;
                if (path.StartsWith(@"%USERPROFILE%\", StringComparison.OrdinalIgnoreCase))
                    path = Path.Combine(profile, path.Substring(14));
                else if (path.StartsWith(@"%APPDATA%\", StringComparison.OrdinalIgnoreCase))
                    path = Path.Combine(profile, AppData, path.Substring(10));
                return string.Equals(path.TrimEnd('\\'), expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string? ReadRedirectedDesktop(RegistryKey ownerHive, string profile)
        {
            using var settings = ownerHive.OpenSubKey(UserShellFolders);
            var value = settings?.GetValue("Desktop", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (value == null) return null;
            if (value.StartsWith(@"%USERPROFILE%\", StringComparison.OrdinalIgnoreCase))
                value = Path.Combine(profile, value.Substring(14));
            var path = FixedLocalPath(value);
            if (path == null || string.Equals(path, Path.Combine(profile, "Desktop"), StringComparison.OrdinalIgnoreCase)) return null;

            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var destinations = machine.OpenSubKey(MachineDestinations);
            if (destinations == null || !IsAdminOwned(destinations)) return null;
            var installed = ReadString(destinations, "DesktopPath");
            return installed != null && string.Equals(path, FixedLocalPath(installed), StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        private static string? ReadString(RegistryKey key, string name) =>
            key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value
                && key.GetValueKind(name) == RegistryValueKind.String ? value : null;

        private static string? Inspect(string profile, string subfolder, string leaf, SecurityIdentifier owner,
            bool directory, string? expected, string? creationDigest) =>
            InspectPinnedPath(profile, subfolder, leaf, owner, directory, expected, creationDigest);

        private static string? InspectPinnedPath(string profile, string subfolder, string leaf, SecurityIdentifier owner,
            bool directory, string? expected, string? creationDigest, bool redirected = false)
        {
            var parent = Path.Combine(profile, subfolder);
            var path = Path.Combine(parent, leaf);
            var directories = new List<(string Path, SafeFileHandle Handle)>();
            try
            {
                // Keep the physical roots and all parents open. Every successive
                // open rejects reparses, checks its canonical name and denies
                // delete/write sharing before proceeding to the next component.
                var root = profile.Substring(0, 3);
                if (!LockDirectory(root)) return null;
                var current = root;
                string? profileIdentity = null;
                foreach (var component in parent.Substring(root.Length).Split('\\'))
                {
                    current = Path.Combine(current, component);
                    if (!LockDirectory(current)) return null;
                    if (!redirected && string.Equals(current, profile, StringComparison.OrdinalIgnoreCase))
                        profileIdentity = GetIdentity(directories[directories.Count - 1].Handle);
                }

                var parentHandle = directories[directories.Count - 1].Handle;
                var volume = redirected ? GetRedirectedVolume(parentHandle) : null;
                if (redirected && volume == null) return null;
                bool exFat = volume?.ExFat == true;
                var parentIdentity = exFat ? GetExFatIdentity(parentHandle) : GetIdentity(parentHandle);
                if (redirected) profileIdentity = volume!.Value.Id;
                if (profileIdentity == null || parentIdentity == null) return null;

                var access = directory ? ReadDirectory : ReadFile;
                if (expected != null) access |= DeleteAccess;
                using var handle = OpenExact(path, access, directory);
                if (handle == null || !GetFileInformationByHandle(handle, out var info) ||
                    (!directory && !IsSingleShortcut(info)) || !PermittedOwner(handle)) return null;

                var leafIdentity = exFat ? GetExFatIdentity(handle) : GetIdentity(handle);
                if (leafIdentity == null || (redirected && GetRedirectedVolume(handle) != volume) ||
                    (redirected && (info.Attributes & (FileAttributes.ReadOnly | FileAttributes.Encrypted)) != 0)) return null;
                string digest = directory ? string.Empty : HashOpenFile(handle);
                if (creationDigest != null && !string.Equals(digest, creationDigest, StringComparison.Ordinal)) return null;

                // Recheck pinned parents and the same inspected leaf after hashing.
                if (directories.Any(item => !IsExactOrdinary(item.Handle, item.Path, true)) ||
                    !IsExactOrdinary(handle, path, directory) || !PermittedOwner(handle) ||
                    !GetFileInformationByHandle(handle, out info) || (!directory && info.LinkCount != 1)) return null;

                var created = ((ulong)info.CreationTimeHigh << 32) | info.CreationTimeLow;
                string fingerprint = $"{profileIdentity}:{parentIdentity}:{leafIdentity}:{created:x16}:{digest}";
                if (expected == null) return fingerprint;
                if (!string.Equals(fingerprint, expected, StringComparison.Ordinal)) return null;

                // Mark this handle for deletion. Windows refuses a nonempty Programs group.
                return DeleteOpenedFile(handle) ? fingerprint : null;

                bool PermittedOwner(SafeFileHandle file) => exFat || (redirected ? OwnerCanDelete(file, owner) : HasOwner(file, owner));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException)
            {
                return null;
            }
            finally
            {
                for (int index = directories.Count - 1; index >= 0; --index)
                    directories[index].Handle.Dispose();
            }

            bool LockDirectory(string directoryPath)
            {
                var handle = OpenExact(directoryPath, ReadDirectory, directory: true);
                if (handle == null) return false;
                directories.Add((directoryPath, handle));
                return true;
            }
        }

        private static bool DeleteOpenedFile(SafeFileHandle handle)
        {
            byte delete = 1;
            return SetFileInformationByHandle(handle, 4, ref delete, 1);
        }

        private static (string Id, bool ExFat)? GetRedirectedVolume(SafeFileHandle handle)
        {
            var filesystem = new StringBuilder(32);
            if (!GetVolumeInformationByHandle(handle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out var flags,
                    filesystem, (uint)filesystem.Capacity) || (flags & 0x00080000) != 0) return null; // FILE_READ_ONLY_VOLUME
            var name = filesystem.ToString();
            bool exFat = name.Equals("exFAT", StringComparison.OrdinalIgnoreCase) && (flags & 8) == 0;
            if (!exFat && ((flags & 8) == 0 || (!name.Equals("NTFS", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("ReFS", StringComparison.OrdinalIgnoreCase)))) return null;

            const string volumePrefix = @"\\?\Volume{";
            var path = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, 1); // VOLUME_NAME_GUID
            if (length <= volumePrefix.Length + 37 || length >= path.Capacity ||
                !path.ToString().StartsWith(volumePrefix, StringComparison.OrdinalIgnoreCase) ||
                path[volumePrefix.Length + 36] != '}' || path[volumePrefix.Length + 37] != '\\' ||
                !Guid.TryParseExact(path.ToString(volumePrefix.Length, 36), "D", out var id)) return null;
            return (id.ToString("D"), exFat);
        }

        private static string? GetExFatIdentity(SafeFileHandle handle)
        {
            // exFAT's legacy index can be reused. Bind it to the mounted volume, creation
            // time, and separately captured digest, and tolerate only a consistent index.
            if (!GetFileInformationByHandle(handle, out var file)) return null;
            return $"{file.Volume:x8}{file.IndexHigh:x8}{file.IndexLow:x8}{file.CreationTimeHigh:x8}{file.CreationTimeLow:x8}";
        }

        private const uint ReadDirectory = 0x00020081; // READ_CONTROL | FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES
        private const uint ReadFile = 0x80000000; // GENERIC_READ
        private const uint DeleteAccess = 0x00010000;

        internal static SafeFileHandle? OpenExact(string path, uint access, bool directory, uint share = 1)
        {
            const uint openExisting = 3;
            const uint openReparsePoint = 0x00200000;
            const uint directorySemantics = 0x02000000;
            var handle = CreateFile(path, access, share, IntPtr.Zero, openExisting,
                openReparsePoint | (directory ? directorySemantics : 0), IntPtr.Zero);
            if (!handle.IsInvalid && IsExactOrdinary(handle, path, directory)) return handle;
            handle.Dispose();
            return null;
        }

        private static bool IsExactOrdinary(SafeFileHandle handle, string expected, bool directory)
        {
            if (GetFileType(handle) != 1 || !GetFileInformationByHandle(handle, out var information) ||
                (information.Attributes & FileAttributes.ReparsePoint) != 0 ||
                ((information.Attributes & FileAttributes.Directory) != 0) != directory) return false;
            var canonical = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandle(handle, canonical, (uint)canonical.Capacity, 0);
            return length > 0 && length < canonical.Capacity &&
                string.Equals(canonical.ToString(), @"\\?\" + expected, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsSingleShortcut(SafeFileHandle handle) =>
            GetFileInformationByHandle(handle, out var information) && IsSingleShortcut(information);

        private static bool IsSingleShortcut(HandleInformation information) => information.LinkCount == 1 &&
            information.SizeHigh == 0 && information.SizeLow > 0 && information.SizeLow <= 1024 * 1024;

        internal static string? GetIdentity(SafeFileHandle handle)
        {
            // FILE_ID_INFO carries the whole identifier on both NTFS and ReFS.
            if (!GetFileInformationByHandleEx(handle, 18, out var value, 24)) return null;
            return string.Format(CultureInfo.InvariantCulture, "{0:x16}{1:x16}{2:x16}", value.Volume, value.IdLow, value.IdHigh);
        }

        private static bool HasOwner(SafeFileHandle handle, SecurityIdentifier owner)
        {
            uint result = GetSecurityInfo(handle, 1, 1, out var sid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var descriptor);
            try { return result == 0 && sid != IntPtr.Zero && owner.Equals(new SecurityIdentifier(sid)); }
            finally { if (descriptor != IntPtr.Zero) LocalFree(descriptor); }
        }

        private static bool OwnerCanDelete(SafeFileHandle handle, SecurityIdentifier owner)
        {
            const uint ownerDaclLabelAndPolicy = 0x55;
            const int deleteOrGenericAll = 0x10010000;
            uint result = GetSecurityInfo(handle, 1, ownerDaclLabelAndPolicy, out _, IntPtr.Zero,
                IntPtr.Zero, IntPtr.Zero, out var descriptor);
            try
            {
                if (result != 0 || descriptor == IntPtr.Zero) return false;
                uint length = GetSecurityDescriptorLength(descriptor);
                if (length < 20 || length > 65536) return false;
                var bytes = new byte[length];
                Marshal.Copy(descriptor, bytes, 0, bytes.Length);
                var security = new RawSecurityDescriptor(bytes, 0);
                if (!owner.Equals(security.Owner) || security.DiscretionaryAcl == null ||
                    !OrdinaryIntegrityAndPolicy(security.SystemAcl)) return false;

                bool allowed = false;
                foreach (GenericAce item in security.DiscretionaryAcl)
                {
                    if ((item.AceFlags & AceFlags.InheritOnly) != 0 || item is not QualifiedAce ace ||
                        (ace.AccessMask & deleteOrGenericAll) == 0) continue;
                    // Decline access even for a deny on an unknown group or conditional ACE.
                    if (ace.AceQualifier == AceQualifier.AccessDenied) return false;
                    if (ace is CommonAce && !ace.IsCallback && ace.AceQualifier == AceQualifier.AccessAllowed &&
                        owner.Equals(ace.SecurityIdentifier)) allowed = true;
                }
                return allowed;
            }
            catch (ArgumentException) { return false; }
            finally { if (descriptor != IntPtr.Zero) LocalFree(descriptor); }
        }

        private static bool OrdinaryIntegrityAndPolicy(RawAcl? acl)
        {
            if (acl == null) return true;
            foreach (GenericAce ace in acl)
            {
                // The queried SACL only contains mandatory labels and scoped policy. Skip
                // policy-managed files and files explicitly placed above normal user integrity.
                if (ace.AceType != (AceType)17 || ace.BinaryLength < 20) return false; // SYSTEM_MANDATORY_LABEL_ACE
                var bytes = new byte[ace.BinaryLength];
                ace.GetBinaryForm(bytes, 0);
                var sid = new SecurityIdentifier(bytes, 8);
                if (sid.Value != "S-1-16-0" && sid.Value != "S-1-16-4096" && sid.Value != "S-1-16-8192") return false;
            }
            return true;
        }

        private static string HashOpenFile(SafeFileHandle handle)
        {
            using var borrowed = new SafeFileHandle(handle.DangerousGetHandle(), ownsHandle: false);
            using var stream = new FileStream(borrowed, FileAccess.Read);
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(stream));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HandleInformation
        {
            public FileAttributes Attributes;
            public uint CreationTimeLow, CreationTimeHigh;
            public uint AccessTimeLow, AccessTimeHigh;
            public uint WriteTimeLow, WriteTimeHigh;
            public uint Volume, SizeHigh, SizeLow, LinkCount, IndexHigh, IndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdentity
        {
            public ulong Volume, IdLow, IdHigh;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32", CharSet = CharSet.Unicode)]
        private static extern uint GetDriveType(string rootPath);
        [DllImport("kernel32")]
        private static extern uint GetFileType(SafeFileHandle handle);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInformation information);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
            out FileIdentity information, uint size);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint size, uint flags);
        [DllImport("kernel32", EntryPoint = "GetVolumeInformationByHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool GetVolumeInformationByHandle(SafeFileHandle handle, IntPtr volumeName, uint volumeNameSize,
            IntPtr serial, IntPtr maximumComponentSize, out uint flags, StringBuilder filesystem, uint filesystemSize);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, ref byte value, uint size);
        [DllImport("advapi32", SetLastError = true)]
        private static extern uint GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInformation,
            out IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);
        [DllImport("advapi32")]
        private static extern uint GetSecurityDescriptorLength(IntPtr descriptor);
        [DllImport("kernel32")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
