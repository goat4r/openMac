using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OpenMac.Setup
{
    internal static class FactoryPreset
    {
        private const string Receipts = @"Software\OpenMAC\Setup\FactoryPresetReceipts";
        private const string FactoryHash = "29106FA8E3C3D9370CED3D1C18F6D99A139710D6F77C8E61D468934DBD7EFEEB";
        private const uint Read = 0x80000000, Write = 0x40000000, Delete = 0x10000;

        internal static bool Process(RegistryKey machine, string path, bool create)
        {
            if (string.IsNullOrEmpty(path) || !string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetFileName(path), "Default.tpf", StringComparison.OrdinalIgnoreCase)) return false;

            var receiptName = Hash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
            if (create)
            {
                using var directory = PinnedDirectory.Open(Path.GetDirectoryName(path)!);
                return directory != null && Seed(machine, directory, receiptName);
            }

            using var receipts = machine.OpenSubKey(Receipts, writable: true);
            if (!(receipts?.GetValue(receiptName) is string proof)) return false;
            try
            {
                using var directory = PinnedDirectory.Open(Path.GetDirectoryName(path)!);
                if (directory == null) return false;
                // The same exclusive handle supplies the identity, bytes and deletion. A replacement cannot redirect it.
                using var file = directory.OpenPreset(Read | Delete, create: false);
                return !file.IsInvalid && TryIdentify(file, out var info) && info.Receipt == proof
                    && info.Size == 327 && MatchesFactory(file) && RemoveByHandle(file);
            }
            finally
            {
                // Full removal relinquishes ownership even when the file was replaced, edited, locked or relocated.
                if (Equals(receipts.GetValue(receiptName), proof)) receipts.DeleteValue(receiptName, false);
            }
        }

        private static bool Seed(RegistryKey machine, PinnedDirectory directory, string receiptName)
        {
            using var resource = typeof(FactoryPreset).Assembly.GetManifestResourceStream("OpenMAC.FactoryPreset");
            if (resource == null) return false;
            using var source = new MemoryStream();
            resource.CopyTo(source);
            var bytes = source.ToArray();
            if (bytes.Length != 327 || Hash(bytes) != FactoryHash) return false;

            FileInfoNative created;
            bool identified;
            using (var fresh = directory.OpenPreset(Read | Write | Delete, create: true))
            {
                // FILE_CREATE never opens or changes an existing preset, even if it has the exact factory bytes.
                if (fresh.IsInvalid) return false;
                identified = TryIdentify(fresh, out created);
                try
                {
                    using var stream = BorrowStream(fresh, FileAccess.Write);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                catch
                {
                    RemoveByHandle(fresh);
                    throw;
                }
            }
            if (!identified) return false;
            // Closing the writing handle commits the file's last-write timestamp before we capture its receipt.
            using var verify = directory.OpenPreset(Read, create: false);
            if (verify.IsInvalid || !TryIdentify(verify, out var installed) || !created.SameFile(installed)
                || installed.Size != 327 || !MatchesFactory(verify)) return false;
            using var receipts = machine.CreateSubKey(Receipts);
            receipts.SetValue(receiptName, installed.Receipt, RegistryValueKind.String);
            return true;
        }

        private static FileStream BorrowStream(SafeFileHandle handle, FileAccess access) =>
            new FileStream(new SafeFileHandle(handle.DangerousGetHandle(), ownsHandle: false), access);

        private static bool MatchesFactory(SafeFileHandle handle)
        {
            using var stream = BorrowStream(handle, FileAccess.Read);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == FactoryHash;
        }

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        private static bool TryIdentify(SafeFileHandle handle, out FileInfoNative info) =>
            GetFileInformationByHandle(handle, out info) && info.Links == 1 && (info.Attributes & (0x10 | 0x400)) == 0
            && (info.IndexHigh != 0 || info.IndexLow != 0);

        private static bool RemoveByHandle(SafeFileHandle handle)
        {
            int deleteFile = 1;
            return SetFileInformationByHandle(handle, 4, ref deleteFile, sizeof(int));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInfoNative
        {
            internal uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh,
                          Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
            internal long Size => ((long)SizeHigh << 32) | SizeLow;
            internal bool SameFile(FileInfoNative other) => Volume == other.Volume && IndexHigh == other.IndexHigh
                && IndexLow == other.IndexLow && CreatedLow == other.CreatedLow && CreatedHigh == other.CreatedHigh;
            internal string Receipt => $"1:{Volume:X8}:{IndexHigh:X8}{IndexLow:X8}:{CreatedHigh:X8}{CreatedLow:X8}:{WriteHigh:X8}{WriteLow:X8}";
        }

        // Open components by name relative to their locked parent. OBJ_DONT_REPARSE also rejects links introduced during a race.
        private sealed class PinnedDirectory : IDisposable
        {
            private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();

            internal static PinnedDirectory? Open(string directory)
            {
                var root = Path.GetPathRoot(directory);
                if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\?\") || root.StartsWith(@"\\.\")) return null;
                var rootPath = root.TrimEnd('\\') + "\\";
                var chain = new PinnedDirectory();
                try
                {
                    var handle = CreateFile(rootPath, 0x80, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
                    chain.handles.Add(handle);
                    if (!IsOrdinaryDirectory(handle) || !HasRootPath(handle, rootPath)) return null;
                    foreach (var part in directory.Substring(root.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (part == "." || part == ".." || part.Contains(":")) return null;
                        handle = OpenRelative(handle, part, 0x80 | 0x20, 3, 1, 1);
                        chain.handles.Add(handle);
                        if (!IsOrdinaryDirectory(handle)) return null;
                    }
                    var result = chain;
                    chain = null!;
                    return result;
                }
                finally { chain?.Dispose(); }
            }

            private static bool HasRootPath(SafeFileHandle handle, string expected)
            {
                var path = new StringBuilder(1024);
                var n = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, 0);
                if (n == 0 || n >= path.Capacity) return false;
                var name = path.ToString();
                if (name.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) name = @"\\" + name.Substring(8);
                else if (name.StartsWith(@"\\?\")) name = name.Substring(4);
                return string.Equals(name.TrimEnd('\\'), expected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }

            private static bool IsOrdinaryDirectory(SafeFileHandle handle) => !handle.IsInvalid && GetFileInformationByHandle(handle, out var info)
                && (info.Attributes & (0x10 | 0x400)) == 0x10;

            internal SafeFileHandle OpenPreset(uint access, bool create) =>
                OpenRelative(handles[handles.Count - 1], "Default.tpf", access, 0, create ? 2u : 1u, 0x40);

            public void Dispose()
            {
                for (int i = handles.Count - 1; i >= 0; --i) handles[i].Dispose();
            }
        }

        private static SafeFileHandle OpenRelative(SafeFileHandle parent, string name, uint access, uint share, uint disposition, uint options)
        {
            var text = Marshal.StringToHGlobalUni(name);
            var descriptor = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(UnicodeString)));
            try
            {
                ushort bytes = checked((ushort)(name.Length * 2));
                Marshal.StructureToPtr(new UnicodeString { Length = bytes, Capacity = (ushort)(bytes + 2), Buffer = text }, descriptor, false);
                var attributes = new ObjectAttributes { Length = Marshal.SizeOf(typeof(ObjectAttributes)), Parent = parent.DangerousGetHandle(), Name = descriptor, Flags = 0x1040 };
                int status = NtCreateFile(out var handle, access | 0x100000, ref attributes, out _, IntPtr.Zero, 0x80,
                    share, disposition, options | 0x00200020, IntPtr.Zero, 0);
                GC.KeepAlive(parent);
                return new SafeFileHandle(status < 0 ? new IntPtr(-1) : handle, ownsHandle: true);
            }
            finally { Marshal.FreeHGlobal(descriptor); Marshal.FreeHGlobal(text); }
        }

        [StructLayout(LayoutKind.Sequential)] private struct UnicodeString { internal ushort Length, Capacity; internal IntPtr Buffer; }
        [StructLayout(LayoutKind.Sequential)] private struct ObjectAttributes { internal int Length; internal IntPtr Parent, Name; internal uint Flags; internal IntPtr Security, Quality; }
        [StructLayout(LayoutKind.Sequential)] private struct IoStatusBlock { internal IntPtr Status, Information; }
        [DllImport("ntdll.dll")] private static extern int NtCreateFile(out IntPtr handle, uint access, ref ObjectAttributes attributes, out IoStatusBlock result, IntPtr size, uint fileAttributes, uint share, uint disposition, uint options, IntPtr data, uint length);
        [DllImport("kernel32", CharSet=CharSet.Unicode)] private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32", CharSet=CharSet.Unicode)] private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
        [DllImport("kernel32")] private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
        [DllImport("kernel32")] private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, ref int info, uint length);
    }
}
