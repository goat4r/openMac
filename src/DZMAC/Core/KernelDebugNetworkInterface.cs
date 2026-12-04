using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Dzmac.Core
{
    // .NET Framework omits some interfaces with no IP stack. Windows still exposes
    // a native interface row and a Network Connections entry for the kernel debugger.
    internal sealed class KernelDebugNetworkInterface : NetworkInterface
    {
        private const string NetworkClass = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
        private const string PnpRoot = @"ROOT\KDNIC";
        private readonly PhysicalAddress _address;

        private KernelDebugNetworkInterface(Guid id, string name, string description, string manufacturer,
            string instance, InterfaceRow row)
        {
            Id = id.ToString("B");
            Name = name;
            Description = description;
            Manufacturer = manufacturer;
            Instance = instance;
            DeviceStarted = ReadDeviceStarted(instance);
            Index = row.Index;
            AdministrativeStatus = row.AdminStatus;
            Speed = row.TransmitSpeed <= long.MaxValue ? (long)row.TransmitSpeed : 0;
            _address = row.AddressLength == 6
                ? new PhysicalAddress(new[] { (byte)row.AddressLow, (byte)(row.AddressLow >> 8),
                    (byte)(row.AddressLow >> 16), (byte)(row.AddressLow >> 24),
                    (byte)row.AddressHigh, (byte)(row.AddressHigh >> 8) })
                : PhysicalAddress.None;
        }

        public override string Id { get; }
        public override string Name { get; }
        public override string Description { get; }
        public override long Speed { get; }
        public override OperationalStatus OperationalStatus => OperationalStatus.NotPresent;
        public override PhysicalAddress GetPhysicalAddress() => _address;
        internal string Manufacturer { get; }
        internal string Instance { get; }
        internal bool? DeviceStarted { get; }
        internal uint AdministrativeStatus { get; }
        internal uint Index { get; }

        private static bool? ReadDeviceStarted(string instance)
        {
            if (CM_Locate_DevNodeW(out var node, instance, 0) != 0 ||
                CM_Get_DevNode_Status(out var status, out _, node, 0) != 0)
                return null;
            const uint started = 0x00000008; // DN_STARTED
            return (status & started) != 0;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

        internal static IReadOnlyList<KernelDebugNetworkInterface> FindMissing(ISet<Guid> alreadyListed)
        {
            var result = new List<KernelDebugNetworkInterface>();
            try
            {
                using var devices = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{PnpRoot}");
                foreach (var child in devices?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var device = devices!.OpenSubKey(child);
                    if (device?.GetValue("Driver") is not string classKey)
                        continue;
                    using var driver = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{classKey}");
                    if (!Guid.TryParse(driver?.GetValue("NetCfgInstanceId") as string, out var id) || alreadyListed.Contains(id))
                        continue;
                    using var connection = Registry.LocalMachine.OpenSubKey($@"{NetworkClass}\{id:B}\Connection");
                    var instance = $@"{PnpRoot}\{child}";
                    if (!string.Equals(instance, connection?.GetValue("PnpInstanceId") as string, StringComparison.OrdinalIgnoreCase)
                        || connection?.GetValue("Name") is not string name || string.IsNullOrWhiteSpace(name))
                        continue;
                    var row = new InterfaceRow();
                    if (ConvertInterfaceGuidToLuid(ref id, out row.Luid) != 0 || GetIfEntry2(ref row) != 0
                        || row.OperStatus != OperationalStatus.NotPresent)
                        continue;

                    result.Add(new KernelDebugNetworkInterface(id, name, driver?.GetValue("DriverDesc") as string ?? string.Empty,
                        driver?.GetValue("ProviderName") as string ?? string.Empty, instance, row));
                    alreadyListed.Add(id);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException)
            {
                Diagnostics.Debug("adapter_discovery_kernel_debug_unavailable", ("message", ex.Message));
            }
            return result;
        }

        // Fixed, pointer-free MIB_IF_ROW2 layout in netioapi.h is the same on x86 and x64.
        [StructLayout(LayoutKind.Explicit, Size = 1352)]
        private struct InterfaceRow
        {
            [FieldOffset(0)] public ulong Luid;
            [FieldOffset(8)] public uint Index;
            [FieldOffset(1056)] public uint AddressLength;
            [FieldOffset(1060)] public uint AddressLow;
            [FieldOffset(1064)] public ushort AddressHigh;
            [FieldOffset(1156)] public OperationalStatus OperStatus;
            [FieldOffset(1160)] public uint AdminStatus;
            [FieldOffset(1192)] public ulong TransmitSpeed;
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint ConvertInterfaceGuidToLuid(ref Guid id, out ulong luid);

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetIfEntry2(ref InterfaceRow row);
    }
}
