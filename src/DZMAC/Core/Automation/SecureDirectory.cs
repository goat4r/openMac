using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Dzmac.Core.Automation
{
    /// <summary>
    ///     Makes sure the folder the background agent reads its rules from can only be changed by administrators. The
    ///     agent runs as SYSTEM, so a folder an ordinary user could write to (for example one they created first in
    ///     %ProgramData%) would let them steer it. The same checks decide whether a program is safe to run as SYSTEM.
    /// </summary>
    internal static class SecureDirectory
    {
        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier CreatorOwner = new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null);
        private static readonly SecurityIdentifier TrustedInstaller = new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        /// <summary>GENERIC_ALL and GENERIC_WRITE: they stay unmapped in rules that are still waiting to be inherited.</summary>
        private const FileSystemRights GenericWriteBits = (FileSystemRights)0x50000000;

        private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericWriteBits;

        /// <summary>What matters on a folder above the program: replacing, renaming or deleting what is inside it.</summary>
        private const FileSystemRights AncestorRights = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericWriteBits;

        /// <summary>The folder that holds the agent's files on every real installation.</summary>
        public static string MachineFolder { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenMAC");

        /// <summary>Test seam: switches the checks off even for the machine folder.</summary>
        internal static bool Enforce { get; set; } = true;

        /// <summary>
        ///     The checks apply to the real machine folder. Tests point the folder somewhere temporary (owned by the test
        ///     user, which the checks would rightly refuse), so only <see cref="MachineFolder"/> is enforced here.
        /// </summary>
        internal static bool Applies(string path)
            => Enforce && string.Equals(Path.GetFullPath(path).TrimEnd('\\'), Path.GetFullPath(MachineFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        internal static bool IsTrustedPrincipal(SecurityIdentifier sid)
            => sid == LocalSystem || sid == Administrators || sid == TrustedInstaller || sid == CreatorOwner;

        /// <summary>Creates the folder; for the machine folder it is also checked and, when its permissions are too loose, repaired.</summary>
        public static void Ensure(string path)
        {
            if (Applies(path))
            {
                EnsureEnforced(path);
            }
            else
            {
                Directory.CreateDirectory(path);
            }
        }

        /// <summary>
        ///     Creates the folder when it is missing, with access for SYSTEM and Administrators only to change it and
        ///     read access for users. An existing folder is checked: one that is a link or is owned by an ordinary user
        ///     is refused, and one owned by an administrator whose permissions are too loose is repaired.
        /// </summary>
        internal static void EnsureEnforced(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path, BuildSecurity());
            }

            var info = new DirectoryInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException($"{path} is a link. Remove it so OpenMAC can create its own folder.");
            }

            var security = info.GetAccessControl();
            if (!IsOwnedByTrusted(security))
            {
                throw new InvalidDataException($"{path} is owned by a user account, not by Windows or the administrators, so OpenMAC will not trust what is in it. Delete the folder as an administrator and run the command again.");
            }

            if (HasUntrustedWriter(security))
            {
                info.SetAccessControl(BuildSecurity());
            }
        }

        /// <summary>
        ///     Checks that nobody but administrators can replace a program the agent will run as SYSTEM: the file, its
        ///     folder and every folder above it must belong to Windows or the administrators, the file and its folder must
        ///     not be writable by ordinary users, and no folder above may let them delete or rename what leads to it. The
        ///     program must be on a local fixed disk. Returns the problem found, or null when it is safe.
        /// </summary>
        public static string? FindUnsafeProgramLocation(string programPath)
        {
            try
            {
                var file = new FileInfo(programPath);
                if (!file.Exists)
                {
                    return $"{programPath} does not exist.";
                }

                var root = Path.GetPathRoot(file.FullName);
                if (string.IsNullOrEmpty(root) || root!.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed)
                {
                    return $"{programPath} is not on a local fixed disk.";
                }

                var fileSecurity = file.GetAccessControl();
                if (!IsOwnedByTrusted(fileSecurity))
                {
                    return $"{programPath} is owned by a user account, not by Windows or the administrators.";
                }

                if (HasUntrustedWriter(fileSecurity))
                {
                    return $"{programPath} can be changed by ordinary users.";
                }

                var directory = file.Directory;
                var first = true;
                while (directory is not null)
                {
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        return $"{directory.FullName} is a link.";
                    }

                    var security = directory.GetAccessControl();
                    if (!IsOwnedByTrusted(security))
                    {
                        return $"{directory.FullName} is owned by a user account, not by Windows or the administrators, so its owner could change who may replace the program the agent runs.";
                    }

                    if (HasUntrustedWriter(security, first ? WriteRights : AncestorRights))
                    {
                        return $"{directory.FullName} can be changed by ordinary users, so one of them could replace the program the agent runs.";
                    }

                    first = false;
                    directory = directory.Parent;
                }

                return null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is InvalidOperationException
                || ex is NotSupportedException || ex is ArgumentException || ex is System.Security.SecurityException)
            {
                return "The permissions of " + programPath + " could not be checked: " + ex.Message;
            }
        }

        internal static bool IsOwnedByTrusted(FileSystemSecurity security)
            => security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && IsTrustedPrincipal(owner);

        /// <summary>
        ///     Whether any principal other than SYSTEM, the administrators and TrustedInstaller is allowed one of the
        ///     rights in <paramref name="mask"/> on this object. Rules that only pass down to child objects do not apply
        ///     to the object itself; each child is checked with its own (inherited) rules.
        /// </summary>
        internal static bool HasUntrustedWriter(FileSystemSecurity security, FileSystemRights mask = WriteRights)
            => security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(rule => rule.AccessControlType == AccessControlType.Allow
                    && (rule.PropagationFlags & PropagationFlags.InheritOnly) == 0
                    && !IsTrustedPrincipal((SecurityIdentifier)rule.IdentityReference)
                    && (rule.FileSystemRights & mask) != 0);

        private static DirectorySecurity BuildSecurity()
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
            return security;
        }

        /// <summary>A file only SYSTEM and Administrators can open, for the machine secret.</summary>
        public static FileSecurity PrivateFileSecurity()
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, AccessControlType.Allow));
            return security;
        }
    }
}
