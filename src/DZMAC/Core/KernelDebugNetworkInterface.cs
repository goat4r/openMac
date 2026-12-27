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
    internal class KernelDebugNetworkInterface : NetworkInterface
    {
        private const string NetworkClass = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
        private const string PnpRoot = @"ROOT\KDNIC";
        private readonly PhysicalAddress _address;

        protected KernelDebugNetworkInterface(Guid id, string name, string description, string manufacturer,
            string instance, InterfaceRow row, bool isDisabledDevice, bool? deviceStarted)
        {
            IsDisabledDevice = isDisabledDevice;
            Id = id.ToString("B");
            Name = name;
            Description = description;
            Manufacturer = manufacturer;
            Instance = instance;
            DeviceStarted = deviceStarted;
            Index = row.Index;
            AdministrativeStatus = isDisabledDevice ? 2u : row.AdminStatus;
            // TMAC shows a disabled connection at 0 bps.
            Speed = isDisabledDevice || row.TransmitSpeed > long.MaxValue ? 0 : (long)row.TransmitSpeed;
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

        /// <summary>A real adapter disabled in Windows (not the kernel debugger): configurable, shown unchecked.</summary>
        internal bool IsDisabledDevice { get; }

        internal static bool IsDeviceDisabled(string instance)
        {
            const uint hasProblem = 0x00000400; // DN_HAS_PROBLEM
            const uint disabled = 22; // CM_PROB_DISABLED
            return CM_Locate_DevNodeW(out var node, instance, 0) == 0
                && CM_Get_DevNode_Status(out var status, out var problem, node, 0) == 0
                && (status & hasProblem) != 0 && problem == disabled;
        }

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

        /// <summary>
        ///     Network Connections entries .NET leaves out: the kernel debugger and, as TMAC lists them (VM, December 6),
        ///     connections whose device is disabled ("Down, Non Operational", unchecked).
        /// </summary>
        internal static IReadOnlyList<KernelDebugNetworkInterface> FindMissing(ISet<Guid> alreadyListed)
        {
            var result = new List<KernelDebugNetworkInterface>();
            try
            {
                const string adapterClass = @"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}";
                using var drivers = Registry.LocalMachine.OpenSubKey(adapterClass);
                foreach (var child in drivers?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var driver = drivers!.OpenSubKey(child);
                    if (!Guid.TryParse(driver?.GetValue("NetCfgInstanceId") as string, out var id) || alreadyListed.Contains(id))
                        continue;
                    using var connection = Registry.LocalMachine.OpenSubKey($@"{NetworkClass}\{id:B}\Connection");
                    if (connection?.GetValue("PnpInstanceId") is not string instance
                        || connection.GetValue("Name") is not string name || string.IsNullOrWhiteSpace(name)
                        || !(instance.StartsWith(PnpRoot + @"\", StringComparison.OrdinalIgnoreCase) || IsDeviceDisabled(instance)))
                        continue;
                    var row = new InterfaceRow();
                    var isDisabled = !instance.StartsWith(PnpRoot + @"\", StringComparison.OrdinalIgnoreCase);
                    // Windows may remove the IP Helper row entirely when Device Manager disables a NIC.
                    // A present PnP device with CM_PROB_DISABLED still has a usable instance ID.
                    var found = ConvertInterfaceGuidToLuid(ref id, out row.Luid) == 0 && GetIfEntry2(ref row) == 0;
                    if (!isDisabled && (!found || row.OperStatus != OperationalStatus.NotPresent)) continue;
                    if (!found) row = default;

                    // The device's friendly name carries the "#2" instance suffix TMAC shows.
                    using var device = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instance}");
                    var description = device?.GetValue("FriendlyName") as string ?? driver?.GetValue("DriverDesc") as string ?? string.Empty;
                    result.Add(new KernelDebugNetworkInterface(id, name, description,
                        driver?.GetValue("ProviderName") as string ?? string.Empty, instance, row, isDisabled, ReadDeviceStarted(instance)));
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
        protected struct InterfaceRow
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
