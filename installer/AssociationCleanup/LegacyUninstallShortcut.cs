using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OpenMac.Setup
{
    internal sealed class LegacyUninstallShortcut : IDisposable
    {
        private const uint ReadDirectory = 0x00020081;
        private const uint ReadFile = 0x80000000;
        private const uint DeleteAccess = 0x00010000;
        private const uint WriteOwner = 0x00080000;
        private const uint OwnerInformation = 1;
        private const uint OwnerGroupDaclInformation = 7;
        private const uint ShareDirectoryReadWrite = 3;
        private const int PropertyStore = unchecked((int)0xA0000009);
        private const int SerializedStorageVersion = 0x53505331;
        private static readonly Guid AppUserModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        private static readonly Guid ShellLinkClass = new Guid("00021401-0000-0000-C000-000000000046");
        private static readonly SecurityIdentifier Administrators =
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly string[] OtherProgramsLinks = { "OpenMAC.lnk", "Help.lnk", "Read Me.lnk", "License.lnk" };

        private readonly string path;
        private readonly SafeFileHandle file;
        private readonly List<SafeFileHandle> parents;
        private bool movedAside;

        private LegacyUninstallShortcut(string path, SafeFileHandle file, List<SafeFileHandle> parents, string identity)
        {
            this.path = path;
            this.file = file;
            this.parents = parents;
            Identity = identity;
        }

        internal string Identity { get; }

        internal string[]? CaptureGroup(RegistryKey receipt, SecurityIdentifier owner) =>
            InspectGroup(receipt, owner, expectedId: null, expectedSecurity: null);

        internal void AdoptGroup(RegistryKey receipt, SecurityIdentifier owner, string expectedId, string expectedSecurity) =>
            InspectGroup(receipt, owner, expectedId, expectedSecurity);

        private string[]? InspectGroup(RegistryKey receipt, SecurityIdentifier owner, string? expectedId, string? expectedSecurity)
        {
            var group = Path.GetDirectoryName(path)!;
            bool adopting = expectedId != null;
            if (!adopting && !string.Equals(receipt.GetValue("OwnsGroup") as string, group, StringComparison.OrdinalIgnoreCase))
                return null;
            using var directory = MachineShortcutReceipt.OpenExact(group, ReadDirectory | (adopting ? WriteOwner : 0), directory: true);
            if (directory == null) return null;
            var id = MachineShortcutReceipt.GetIdentity(directory);
            if (id == null || (adopting && id != expectedId)) return null;

            var links = new List<SafeFileHandle>();
            try
            {
                var attributes = File.GetAttributes(group);
                const FileAttributes custom = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly;
                if ((attributes & custom) != 0) return null;
                var security = GetGroupSecurity(directory, owner, out var previousOwner);
                if (security == null) return null;
                security = (int)attributes + ":" + security;
                if (adopting && security != expectedSecurity) return null;

                using var sha = SHA256.Create();
                foreach (var name in OtherProgramsLinks)
                {
                    if (receipt.GetValue("P-" + name) is not string expected || expected.Length != 44) return null;
                    var link = MachineShortcutReceipt.OpenExact(Path.Combine(group, name), ReadFile, directory: false);
                    if (link == null) return null;
                    links.Add(link);
                    if (!MachineShortcutReceipt.IsSingleShortcut(link)) return null;
                    using var borrowed = new SafeFileHandle(link.DangerousGetHandle(), false);
                    using var stream = new FileStream(borrowed, FileAccess.Read);
                    if (Convert.ToBase64String(sha.ComputeHash(stream)) != expected) return null;
                }
                // Each expected item is held open without write or delete sharing.
                // A folder with any additional entry is outside the legacy receipt.
                using var entries = Directory.EnumerateFileSystemEntries(group).GetEnumerator();
                int count = 0;
                while (entries.MoveNext())
                    if (++count > OtherProgramsLinks.Length + 1) return null;
                if (count != OtherProgramsLinks.Length + 1) return null;

                if (adopting)
                {
                    // The current product has recreated every child, and the
                    // original per-user receipt proved this exact group. Leave
                    // the existing inherited permissions and group SID intact.
                    receipt.SetValue("OwnsGroup", group);
                    if (!owner.Equals(previousOwner))
                    {
                        var sid = new byte[owner.BinaryLength];
                        owner.GetBinaryForm(sid, 0);
                        if (SetSecurityInfo(directory, 1, OwnerInformation, sid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0)
                        {
                            receipt.DeleteValue("OwnsGroup", false);
                            return null;
                        }
                    }
                }
                return new[] { id, security };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally { foreach (var link in links) link.Dispose(); }
        }

        private static string? GetGroupSecurity(SafeFileHandle directory, SecurityIdentifier owner, out SecurityIdentifier? previousOwner)
        {
            previousOwner = null;
            uint result = GetSecurityInfo(directory, 1, OwnerGroupDaclInformation, out _, out _, out _, IntPtr.Zero, out var descriptor);
            try
            {
                if (result != 0 || descriptor == IntPtr.Zero) return null;
                uint length = GetSecurityDescriptorLength(descriptor);
                if (length < 20 || length > 65536) return null;
                var bytes = new byte[length];
                Marshal.Copy(descriptor, bytes, 0, bytes.Length);
                var security = new RawSecurityDescriptor(bytes, 0);
                previousOwner = security.Owner;
                var acl = security.DiscretionaryAcl;
                if ((!owner.Equals(previousOwner) && !Administrators.Equals(previousOwner)) || acl == null || acl.Count == 0 ||
                    (security.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0)
                    return null;
                foreach (GenericAce entry in acl)
                    if ((entry.AceFlags & AceFlags.Inherited) == 0) return null;
                using var sha = SHA256.Create();
                return Convert.ToBase64String(sha.ComputeHash(bytes));
            }
            finally { if (descriptor != IntPtr.Zero) LocalFree(descriptor); }
        }

        internal static LegacyUninstallShortcut? Open(string path, string digest, string? expectedIdentity = null)
        {
            var directory = Path.GetDirectoryName(path)!;
            var root = Path.GetPathRoot(directory);
            if (root == null || root.Length != 3 || root[1] != ':' || root[2] != '\\') return null;

            var parents = new List<SafeFileHandle>();
            SafeFileHandle? file = null;
            bool opened = false;
            try
            {
                if (!Pin(root)) return null;
                var current = root;
                foreach (var component in directory.Substring(root.Length).Split('\\'))
                {
                    current = Path.Combine(current, component);
                    if (!Pin(current)) return null;
                }

                file = MachineShortcutReceipt.OpenExact(path, ReadFile | (expectedIdentity == null ? 0 : DeleteAccess), directory: false);
                if (file == null || !MachineShortcutReceipt.IsSingleShortcut(file)) return null;
                var identity = MachineShortcutReceipt.GetIdentity(file);
                if (identity == null || (expectedIdentity != null && identity != expectedIdentity)) return null;
                using var borrowed = new SafeFileHandle(file.DangerousGetHandle(), false);
                using var stream = new FileStream(borrowed, FileAccess.Read);
                var bytes = new byte[checked((int)stream.Length)];
                int position = 0;
                while (position < bytes.Length)
                {
                    int read = stream.Read(bytes, position, bytes.Length - position);
                    if (read == 0) return null;
                    position += read;
                }
                if (!MatchesOriginal(bytes, digest)) return null;
                opened = true;
                return new LegacyUninstallShortcut(path, file, parents, identity);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally
            {
                if (!opened)
                {
                    file?.Dispose();
                    for (int i = parents.Count - 1; i >= 0; --i) parents[i].Dispose();
                }
            }

            bool Pin(string parent)
            {
                var handle = MachineShortcutReceipt.OpenExact(parent, ReadDirectory, directory: true, share: ShareDirectoryReadWrite);
                if (handle == null) return false;
                parents.Add(handle);
                return true;
            }
        }

        internal bool MoveAside()
        {
            var backup = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
            movedAside = Rename(backup);
            return movedAside;
        }

        internal void Complete()
        {
            byte delete = 1;
            if (!SetDisposition(file, 4, ref delete, 1))
                throw new IOException("Windows could not retire the verified legacy shortcut.");
            movedAside = false;
        }

        public void Dispose()
        {
            try
            {
                if (movedAside && !Rename(path))
                    throw new IOException("Windows could not restore the legacy shortcut to its original name.");
            }
            finally
            {
                file.Dispose();
                for (int i = parents.Count - 1; i >= 0; --i) parents[i].Dispose();
            }
        }

        private bool Rename(string destination)
        {
            // FILE_RENAME_INFO with ReplaceIfExists and RootDirectory both zero.
            var name = Encoding.Unicode.GetBytes(destination);
            int lengthOffset = 2 * IntPtr.Size;
            int nameOffset = lengthOffset + sizeof(uint);
            var buffer = new byte[nameOffset + name.Length + sizeof(char)];
            Buffer.BlockCopy(BitConverter.GetBytes((uint)name.Length), 0, buffer, lengthOffset, sizeof(uint));
            Buffer.BlockCopy(name, 0, buffer, nameOffset, name.Length);
            return SetRename(file, 3, buffer, (uint)buffer.Length);
        }

        private static bool MatchesOriginal(byte[] bytes, string originalDigest)
        {
            using var sha = SHA256.Create();
            if (Convert.ToBase64String(sha.ComputeHash(bytes)) == originalDigest) return true;

            // Windows may append a single AppUserModel.ExcludedFromLauncher value.
            // Prove equivalence by undoing that exact storage entry and hashing every byte.
            int offset = FindExtraData(bytes);
            if (offset < 0) return false;
            for (int block = offset; block <= bytes.Length - 8;)
            {
                int length = BitConverter.ToInt32(bytes, block);
                if (length < 8 || length > bytes.Length - block) return false;
                int end = block + length;
                if (BitConverter.ToInt32(bytes, block + 4) == PropertyStore)
                {
                    int first = block + 8;
                    for (int item = first; item <= end - 4;)
                    {
                        int size = BitConverter.ToInt32(bytes, item);
                        if (size < 28 || size > end - item) break;
                        if (IsLauncherExclusion(bytes, item, size))
                        {
                            if (MatchesWithout(item, size, block, length - size)) return true;
                            if (item == first && item + size == end - sizeof(uint) &&
                                MatchesWithout(block, length, -1, 0)) return true;
                        }
                        item += size;
                    }
                }
                block = end;
            }
            return false;

            bool MatchesWithout(int start, int count, int block, int blockSize)
            {
                var original = new byte[bytes.Length - count];
                Buffer.BlockCopy(bytes, 0, original, 0, start);
                Buffer.BlockCopy(bytes, start + count, original, start, bytes.Length - start - count);
                if (block >= 0) Buffer.BlockCopy(BitConverter.GetBytes(blockSize), 0, original, block, sizeof(int));
                return Convert.ToBase64String(sha.ComputeHash(original)) == originalDigest;
            }
        }

        private static bool IsLauncherExclusion(byte[] bytes, int offset, int size)
        {
            if (size != 45 || BitConverter.ToInt32(bytes, offset + 4) != SerializedStorageVersion) return false;
            var guid = new byte[16];
            Buffer.BlockCopy(bytes, offset + 8, guid, 0, guid.Length);
            return new Guid(guid) == AppUserModel &&
                BitConverter.ToInt32(bytes, offset + 24) == 17 && // Integer-name property record size
                BitConverter.ToInt32(bytes, offset + 28) == 23 && bytes[offset + 32] == 0 &&
                BitConverter.ToInt32(bytes, offset + 33) == 19 && // VT_UI4, followed by two zero reserved bytes
                BitConverter.ToInt32(bytes, offset + 37) == 1 &&
                BitConverter.ToInt32(bytes, offset + 41) == 0;
        }

        private static int FindExtraData(byte[] bytes)
        {
            const int header = 0x4c;
            if (bytes.Length < header || BitConverter.ToInt32(bytes, 0) != header) return -1;
            var guid = new byte[16];
            Buffer.BlockCopy(bytes, 4, guid, 0, guid.Length);
            if (new Guid(guid) != ShellLinkClass) return -1;

            int flags = BitConverter.ToInt32(bytes, 20);
            int offset = header;
            if ((flags & 1) != 0 && !SkipString(1)) return -1; // LinkTargetIDList length is also a UInt16.
            if ((flags & 2) != 0)
            {
                if (offset > bytes.Length - sizeof(int)) return -1;
                int length = BitConverter.ToInt32(bytes, offset);
                if (length < sizeof(int) || length > bytes.Length - offset) return -1;
                offset += length;
            }
            int width = (flags & 128) != 0 ? 2 : 1;
            for (int bit = 4; bit <= 64; bit <<= 1)
                if ((flags & bit) != 0 && !SkipString(width)) return -1;
            return offset;

            bool SkipString(int unitWidth)
            {
                if (offset > bytes.Length - sizeof(ushort)) return false;
                int size = BitConverter.ToUInt16(bytes, offset) * unitWidth + sizeof(ushort);
                if (size > bytes.Length - offset) return false;
                offset += size;
                return true;
            }
        }

        [DllImport("kernel32", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
        private static extern bool SetRename(SafeFileHandle handle, int infoClass, byte[] info, uint size);
        [DllImport("kernel32", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
        private static extern bool SetDisposition(SafeFileHandle handle, int infoClass, ref byte value, uint size);
        [DllImport("advapi32")]
        private static extern uint GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInformation,
            out IntPtr owner, out IntPtr group, out IntPtr dacl, IntPtr sacl, out IntPtr descriptor);
        [DllImport("advapi32")]
        private static extern uint SetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInformation,
            byte[] owner, IntPtr group, IntPtr dacl, IntPtr sacl);
        [DllImport("advapi32")]
        private static extern uint GetSecurityDescriptorLength(IntPtr descriptor);
        [DllImport("kernel32")]
        private static extern IntPtr LocalFree(IntPtr memory);
    }
}
