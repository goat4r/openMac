using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Dzmac.Core
{
    /// <summary>
    ///     Reads an adapter's permanent (factory) MAC address: the address burnt into the hardware, which a
    ///     NetworkAddress override does not change. TMAC instead remembered the first address it saw, so an adapter
    ///     that was already changed when TMAC first ran "restored" to the wrong address.
    /// </summary>
    internal static class PermanentAddressReader
    {
        private const uint IoctlNdisQueryGlobalStats = 0x00170002;
        private const uint Oid8023PermanentAddress = 0x01010101;
        private const uint FileShareReadWrite = 0x00000003;
        private const uint OpenExisting = 3;

        /// <summary>Test seam: (interface GUID in braces) -> permanent address or null.</summary>
        internal static Func<string, MacAddress?>? Override { get; set; }

        /// <summary>The factory address of the adapter whose NetCfgInstanceId is <paramref name="interfaceId"/>, or null.</summary>
        public static MacAddress? TryRead(string? interfaceId)
        {
            if (string.IsNullOrWhiteSpace(interfaceId) || !Guid.TryParse(interfaceId, out var guid))
            {
                return null;
            }

            if (Override is { } read)
            {
                return read(guid.ToString("B"));
            }

            // A factory address never changes, so each adapter is asked once per process (including "none").
            return Cache.GetOrAdd(guid, id => new Lazy<MacAddress?>(() => TryReadFromDriver(id) ?? TryReadFromWmi(id))).Value;
        }

        private static readonly ConcurrentDictionary<Guid, Lazy<MacAddress?>> Cache = new ConcurrentDictionary<Guid, Lazy<MacAddress?>>();

        /// <summary>Asks the miniport driver for OID_802_3_PERMANENT_ADDRESS through \\.\{GUID}.</summary>
        internal static MacAddress? TryReadFromDriver(Guid interfaceId)
        {
            using var device = CreateFileW(@"\\.\" + interfaceId.ToString("B").ToUpperInvariant(), 0, FileShareReadWrite,
                IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (device.IsInvalid)
            {
                return null;
            }

            var oid = BitConverter.GetBytes(Oid8023PermanentAddress);
            var buffer = new byte[16];
            if (!DeviceIoControl(device, IoctlNdisQueryGlobalStats, oid, (uint)oid.Length, buffer, (uint)buffer.Length, out var returned, IntPtr.Zero)
                || returned < 6)
            {
                return null;
            }

            return ToAddress(buffer);
        }

        /// <summary>MSFT_NetAdapter.PermanentAddress (Windows 8 and later).</summary>
        internal static MacAddress? TryReadFromWmi(Guid interfaceId)
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\StandardCimv2");
                var query = new ObjectQuery($"SELECT PermanentAddress FROM MSFT_NetAdapter WHERE InterfaceGuid = '{interfaceId.ToString("B").ToUpperInvariant()}'");
                using var searcher = new ManagementObjectSearcher(scope, query) { Options = { Timeout = TimeSpan.FromSeconds(3) } };
                foreach (ManagementObject adapter in searcher.Get())
                {
                    using (adapter)
                    {
                        var text = (adapter["PermanentAddress"] as string)?.Replace("-", string.Empty).Replace(":", string.Empty);
                        if (text is { Length: 12 } && MacAddress.IsValidMac(text) && text != "000000000000")
                        {
                            return new MacAddress(text);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is ManagementException || ex is COMException || ex is UnauthorizedAccessException || ex is TimeoutException)
            {
                Diagnostics.Warning("permanent_address_wmi_failed", ex.Message, ("interface", interfaceId.ToString("B")));
            }

            return null;
        }

        internal static MacAddress? ToAddress(byte[] bytes)
        {
            if (bytes.Length < 6)
            {
                return null;
            }

            var allZero = true;
            for (var i = 0; i < 6; i++)
            {
                allZero &= bytes[i] == 0;
            }

            // An all-zero or multicast "permanent" address means the driver has none to report.
            if (allZero || (bytes[0] & 0x01) != 0)
            {
                return null;
            }

            return new MacAddress(MacAddress.MacToString(new[] { bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5] }));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
            uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, byte[] inBuffer, uint inBufferSize,
            byte[] outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);
    }
}
