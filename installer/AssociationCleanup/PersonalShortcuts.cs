using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OpenMac.Setup
{
    internal static class PersonalShortcuts
    {
        private const string Receipts = @"Software\OpenMAC\Setup\PersonalShortcuts";
        private const string LegacyMigrations = @"Software\OpenMAC\Setup\LegacyUninstallMigrations";
        private const string UninstallLinkName = "Uninstall OpenMAC.lnk";
        private const string LegacyProduct = "{658899A4-F50E-4529-A6EF-44C2F1E33B41}";

        internal static bool Run(string[] args)
        {
            if (!Guid.TryParseExact(args[2], "B", out var product) || args[3].Any(c => "DSP".IndexOf(c) < 0)
                || !MatchesPath(args[1], Path.GetFullPath(args[1])) || !MatchesPath(Path.GetFileName(args[1]), "OpenMAC.exe")) return false;

            var commonFilesFolder = Environment.Is64BitOperatingSystem
                ? Environment.SpecialFolder.CommonProgramFilesX86
                : Environment.SpecialFolder.CommonProgramFiles;
            var commonFiles = Environment.GetFolderPath(commonFilesFolder, Environment.SpecialFolderOption.DoNotVerify);
            if (args[3].Contains("P") && string.IsNullOrWhiteSpace(commonFiles)) return false;

            var paths = GetPersonalFolderPaths();
            if (paths.Any(string.IsNullOrWhiteSpace)) return args[3].Length == 0;
            var desktop = Path.Combine(paths[0], "OpenMAC.lnk");
            var start = Path.Combine(paths[1], "OpenMAC.lnk");
            var group = Path.Combine(paths[2], "OpenMAC");
            // A different account can remove a per-machine product. Never modify its personal folders.
            if (!MatchesPath(args[4], desktop) || !MatchesPath(args[5], start) || !MatchesPath(args[6], group))
                return args[3].Length == 0;

            var installer = Path.Combine(commonFiles, "OpenMAC", "OpenMAC.Remove.exe");
            string[]? migration = null;
            if (args.Length == 8 && IsLegacyProduct(args[7]))
            {
                using (var ticket = Registry.CurrentUser.OpenSubKey(LegacyMigrations + "\\" + product.ToString("B")))
                    migration = ticket?.GetValue("Shortcut") as string[];
                DiscardLegacyMigration(product);
                if (migration?.Length is not (2 or 4) || !MatchesPath(GetLegacyPath(), Path.Combine(group, UninstallLinkName)))
                    migration = null;
            }
            Synchronize(Registry.CurrentUser, product, args[1], installer, desktop, start, group, args[3], migration);
            return true;
        }

        private static bool MatchesPath(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        internal static bool IsLegacyProduct(string product) => MatchesPath(product, LegacyProduct);

        internal static void CaptureLegacyMigration(Guid product, SecurityIdentifier caller, string relatedProducts)
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.IsSystem || !caller.Equals(identity.User) || !IsLegacyProduct(relatedProducts)) return;
            DiscardLegacyMigration(product);
            const int installed = 5; // INSTALLSTATE_DEFAULT
            if (MsiQueryProductState(LegacyProduct) != installed) return;

            var path = GetLegacyPath();
            if (path == null) return;
            using var original = Registry.CurrentUser.OpenSubKey(Receipts + "\\" + new Guid(LegacyProduct).ToString("B"));
            if (original == null) return;
            var proof = original.GetValue("P-" + UninstallLinkName) as string;
            if (proof?.Length != 44) return;
            using var shortcut = LegacyUninstallShortcut.Open(path, proof);
            if (shortcut == null) return;

            // The cached legacy MSI removes its per-user digest while uninstalling.
            // Capture its group only when the old receipt and every child still match.
            // Commit verifies the same ordinary directory before taking ownership.
            var group = shortcut.CaptureGroup(original, caller);
            using var ticket = Registry.CurrentUser.CreateSubKey(LegacyMigrations + "\\" + product.ToString("B"));
            var migration = group == null ? new[] { proof, shortcut.Identity } : new[] { proof, shortcut.Identity, group[0], group[1] };
            ticket.SetValue("Shortcut", migration, RegistryValueKind.MultiString);
        }

        internal static void DiscardLegacyMigration(Guid product)
        {
            using var migrations = Registry.CurrentUser.OpenSubKey(LegacyMigrations, writable: true);
            migrations?.DeleteSubKey(product.ToString("B"), false);
        }

        private static string? GetLegacyPath()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(profile)) return null;
            var programs = Path.Combine(profile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs");
            return MatchesPath(GetPersonalFolderPaths()[2], programs)
                ? Path.Combine(programs, "OpenMAC", UninstallLinkName) : null;
        }

        [DllImport("msi.dll", CharSet = CharSet.Unicode)]
        private static extern int MsiQueryProductState(string product);

        internal static string[] GetPersonalFolderPaths()
        {
            var folders = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.Programs };
            return folders.Select(f => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify)).ToArray();
        }

        internal static void Synchronize(RegistryKey user, Guid product, string app, string installer,
                                         string desktop, string start, string group, string selected, string[]? migration = null)
        {
            var key = Receipts + "\\" + product.ToString("B");
            var appDirectory = app.Length == 0 ? string.Empty : Path.GetDirectoryName(app)!;
            var installed = new List<(string Path, string Receipt)>();
            using var receipt = selected.Length == 0 ? user.OpenSubKey(key, writable: true) : user.CreateSubKey(key);
            if (receipt == null) return;
            using var identity = selected.Length == 0 ? null : WindowsIdentity.GetCurrent();
            var owner = identity?.User;
            bool createdGroup = false;
            try
            {
                if (selected.Contains("P") && !Directory.Exists(group))
                {
                    createdGroup = CreateGroup(group, owner);
                    if (createdGroup) receipt.SetValue("OwnsGroup", group);
                }
                Sync('D', desktop, "OpenMAC", app);
                Sync('S', start, "OpenMAC", app);
                Sync('P', Path.Combine(group, "OpenMAC.lnk"), "OpenMAC", app);
                Sync('P', Path.Combine(group, "Help.lnk"), "Help", Path.Combine(appDirectory, "help.html"));
                Sync('P', Path.Combine(group, "Read Me.lnk"), "Read Me File", Path.Combine(appDirectory, "Read Me.txt"));
                Sync('P', Path.Combine(group, "License.lnk"), "GNU General Public License", Path.Combine(appDirectory, "LICENSE.txt"));
                Sync('P', Path.Combine(group, UninstallLinkName), "Completely Remove OpenMAC From Your Computer", installer,
                     product.ToString("B").ToUpperInvariant(), uninstallLink: true);
                if (!createdGroup && selected.Contains("P") && owner != null && migration?.Length == 4 &&
                    receipt.GetValue("P-" + UninstallLinkName) is string newProof)
                {
                    using var shortcut = LegacyUninstallShortcut.Open(Path.Combine(group, UninstallLinkName), newProof);
                    shortcut?.AdoptGroup(receipt, owner, migration[2], migration[3]);
                }
                if (!selected.Contains("P") && Equals(receipt.GetValue("OwnsGroup"), group))
                {
                    RemoveEmptyGroup(group);
                    receipt.DeleteValue("OwnsGroup", false);
                }
            }
            catch
            {
                foreach (var link in installed)
                {
                    RemoveOwned(link.Path, receipt.GetValue(link.Receipt) as string);
                    receipt.DeleteValue(link.Receipt, false);
                }
                if (createdGroup) { RemoveEmptyGroup(group); receipt.DeleteValue("OwnsGroup", false); }
                throw;
            }
            if (receipt.ValueCount == 0 && receipt.SubKeyCount == 0) user.DeleteSubKey(key, false);

            void Sync(char feature, string path, string description, string target, string arguments = "", bool uninstallLink = false)
            {
                string name = feature + "-" + Path.GetFileName(path);
                if (feature == 'P' && Directory.Exists(group) && (File.GetAttributes(group) & FileAttributes.ReparsePoint) != 0) return;
                if (selected.IndexOf(feature) < 0)
                {
                    RemoveOwned(path, receipt.GetValue(name) as string);
                    receipt.DeleteValue(name, false);
                    return;
                }
                bool exists = File.Exists(path) || Directory.Exists(path);
                using var legacy = exists && uninstallLink && migration != null
                    ? LegacyUninstallShortcut.Open(path, migration[0], migration[1])
                    : null;
                if (exists && legacy == null) return;
                var directory = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(directory);
                var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".lnk");
                try
                {
                    WriteLink(temp, target, arguments, description, arguments.Length == 0 ? appDirectory : "", uninstallLink);
                    var proof = Digest(temp);
                    bool redirectedDesktop = feature == 'D' && !MatchesPath(directory,
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop"));
                    var ownedStage = StageOwnedLink(temp, owner, proof, redirectedDesktop);
                    try
                    {
                        if (legacy != null && !legacy.MoveAside()) return;
                        // File.Move on this volume refuses replacement, including a link added concurrently.
                        File.Move(ownedStage ?? temp, path);
                        try
                        {
                            receipt.SetValue(name, proof);
                            legacy?.Complete();
                        }
                        catch
                        {
                            RemoveOwned(path, proof);
                            receipt.DeleteValue(name, false);
                            throw;
                        }
                    }
                    finally { if (ownedStage != null) RemoveOwned(ownedStage, proof); }
                    installed.Add((path, name));
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }

        private static string Digest(string path)
        {
            using var file = File.OpenRead(path);
            return Digest(file);
        }

        private static string Digest(Stream file)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(file));
        }

        private static string? StageOwnedLink(string source, SecurityIdentifier? owner, string proof, bool grantOwnerDelete)
        {
            if (owner == null) return null;
            var path = Path.Combine(Path.GetDirectoryName(source)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
            const uint readWrite = 0xC0000000;
            const uint writeDac = 0x00040000;
            const uint shareRead = 1;
            const uint createNew = 1;
            const uint ordinaryFile = 128;
            var security = OwnerAttributes(owner);
            SafeFileHandle handle;
            try
            {
                // COM controls how it saves the original link. Assign the owner only as this new
                // file is created, and move it to the final name after verifying the copied bytes.
                uint access = grantOwnerDelete ? readWrite | writeDac : readWrite;
                handle = CreateFileWithOwner(path, access, shareRead, ref security, createNew, ordinaryFile, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    if (OwnerDescriptorUnavailable(error)) return null;
                    throw new Win32Exception(error);
                }
            }
            finally { Marshal.FreeHGlobal(security.Descriptor); }
            try
            {
                using (handle)
                using (var stage = new FileStream(handle, FileAccess.ReadWrite))
                using (var original = File.OpenRead(source))
                {
                    if (grantOwnerDelete) GrantOwnerDelete(stage, owner);
                    original.CopyTo(stage);
                    stage.Position = 0;
                    if (!string.Equals(proof, Digest(stage), StringComparison.Ordinal))
                        throw new IOException("The personal shortcut changed before it was published.");
                }
                return path;
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }

        private static bool CreateGroup(string path, SecurityIdentifier? owner)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (owner != null)
            {
                var security = OwnerAttributes(owner);
                try
                {
                    if (CreateDirectoryWithOwner(path, ref security)) return true;
                    int error = Marshal.GetLastWin32Error();
                    if (error == 183 && Directory.Exists(path)) return false;
                    if (!OwnerDescriptorUnavailable(error)) throw new Win32Exception(error);
                }
                finally { Marshal.FreeHGlobal(security.Descriptor); }
            }

            if (CreateNativeDirectory(path, IntPtr.Zero)) return true;
            int fallbackError = Marshal.GetLastWin32Error();
            if (fallbackError == 183 && Directory.Exists(path)) return false;
            throw new Win32Exception(fallbackError);
        }

        private static void GrantOwnerDelete(FileStream stage, SecurityIdentifier owner)
        {
            try
            {
                // Supplement the inherited ACL only on this newly created file handle.
                var security = stage.GetAccessControl();
                security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.Delete, AccessControlType.Allow));
                stage.SetAccessControl(security);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                // A redirected filesystem can support normal links without supporting ACLs.
            }
        }

        private static CreationSecurity OwnerAttributes(SecurityIdentifier owner)
        {
            // Leave the DACL absent so Windows applies the normal inherited permissions.
            var descriptor = new RawSecurityDescriptor(ControlFlags.None, owner, null, null, null);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            var pointer = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return new CreationSecurity { Size = Marshal.SizeOf<CreationSecurity>(), Descriptor = pointer };
        }

        // Redirected folders can support shortcut creation without accepting an explicit owner.
        private static bool OwnerDescriptorUnavailable(int error) =>
            error is 1 or 5 or 50 or 87 or 1307 or 1314 or 1338;

        [StructLayout(LayoutKind.Sequential)]
        private struct CreationSecurity
        {
            internal int Size;
            internal IntPtr Descriptor;
            internal int InheritHandle;
        }

        [DllImport("kernel32", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CreateDirectoryWithOwner(string path, ref CreationSecurity security);
        [DllImport("kernel32", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool CreateNativeDirectory(string path, IntPtr security);
        [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileWithOwner(string path, uint access, uint share,
            ref CreationSecurity security, uint disposition, uint flags, IntPtr template);

        private static void RemoveOwned(string path, string? proof)
        {
            if (proof == null || !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
            // Compare and remove the same open file while denying replacement or writes.
            using var handle = CreateFile(path, 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
            if (handle.IsInvalid) return;
            using var stream = new FileStream(new SafeFileHandle(handle.DangerousGetHandle(), false), FileAccess.Read);
            using var sha = SHA256.Create();
            if (Convert.ToBase64String(sha.ComputeHash(stream)) != proof) return;
            int delete = 1;
            if (!SetFileInformationByHandle(handle, 4, ref delete, sizeof(int)))
                throw new IOException("Windows could not remove the personal shortcut.");
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref int value, uint size);

        private static void RemoveEmptyGroup(string path)
        {
            if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0
                && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path, false);
        }

        private static void WriteLink(string path, string target, string arguments, string description, string workingDirectory, bool uninstallLink)
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
            var shell = Activator.CreateInstance(shellType)!;
            try
            {
                var link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
                try
                {
                    var type = link.GetType();
                    void Set(string property, object value) => type.InvokeMember(property, BindingFlags.SetProperty, null, link, new[] { value });
                    Set("TargetPath", target);
                    Set("Arguments", arguments);
                    Set("Description", description);
                    Set("WorkingDirectory", workingDirectory);
                    type.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, Array.Empty<object>());
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }

            if (uninstallLink) SetUninstallLinkProperties(path);
        }

        private static void SetUninstallLinkProperties(string path)
        {
            const uint forceNoLinkTrack = 0x00040000;
            const int readWrite = 2; // STGM_READWRITE
            var shellLinkType = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), throwOnError: true)!;
            var shellLink = Activator.CreateInstance(shellLinkType)!;
            try
            {
                var file = (System.Runtime.InteropServices.ComTypes.IPersistFile)shellLink;
                var data = (IShellLinkDataList)shellLink;
                file.Load(path, readWrite);
                data.GetFlags(out uint flags);
                data.SetFlags(flags | forceNoLinkTrack);

                // Match the ExcludedFromLauncher property Windows adds when it indexes
                // this uninstall command, before hashing the generated shortcut.
                var excludedFromLauncher = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 23);
                const ushort unsignedInteger = 19; // VT_UI4
                var value = new PropertyValue { Type = unsignedInteger, Value = new UIntPtr(1) };
                var properties = (IPropertyStore)shellLink;
                properties.SetValue(ref excludedFromLauncher, ref value);
                properties.Commit();
                file.Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(shellLink); }
        }

        [ComImport, Guid("45E2B4AE-B1C3-11D0-B92F-00A0C90312E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkDataList
        {
            void AddDataBlock(IntPtr block);
            void CopyDataBlock(uint signature, out IntPtr block);
            void RemoveDataBlock(uint signature);
            void GetFlags(out uint flags);
            void SetFlags(uint flags);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            internal Guid Format;
            internal uint Id;

            internal PropertyKey(Guid format, uint id)
            {
                Format = format;
                Id = id;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyValue
        {
            internal ushort Type, Reserved1, Reserved2, Reserved3;
            internal UIntPtr Value, Padding;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
            void SetValue(ref PropertyKey key, ref PropertyValue value);
            void Commit();
        }
    }
}
