using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Dzmac.Core
{
    /// <summary>What Windows still stores about an adapter whose hardware is no longer connected.</summary>
    internal sealed class RemovedAdapter
    {
        public RemovedAdapter(Guid id, string name, string description, string instanceId)
        {
            Id = id;
            Name = name;
            Description = description;
            InstanceId = instanceId;
        }

        public Guid Id { get; }
        public string Name { get; }
        public string Description { get; }
        public string InstanceId { get; }
    }

    /// <summary>
    ///     Finds and removes the records of physically removed adapters. Windows drops such an adapter from .NET's
    ///     interface list, WMI and IP Helper, so the normal discovery never returns it. Only the registry and the
    ///     device manager's non-present device remain.
    /// </summary>
    internal static class RemovedAdapters
    {
        private const string NetClass = "{4D36E972-E325-11CE-BFC1-08002BE10318}";
        private const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\" + NetClass;
        private const string NetworkKey = @"SYSTEM\CurrentControlSet\Control\Network\" + NetClass;

        // Seams for tests.
        internal static Func<IReadOnlyList<RemovedAdapter>> ReadRecords = ReadRecordsNative;
        internal static Func<string, bool> IsGone = IsGoneNative;
        internal static Func<string, int> RemoveDevice = DeviceStateChanger.RemoveDeviceNative;

        /// <summary>Every adapter with stored records whose device is not connected.</summary>
        public static IReadOnlyList<RemovedAdapter> List()
            => ReadRecords().Where(adapter => IsGone(adapter.InstanceId)).OrderBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Track Device Manager state separately from cable and Wi-Fi link status.</summary>
        public static HashSet<(Guid Id, bool Disabled)> Connected()
            => Connected(KernelDebugNetworkInterface.IsDeviceDisabled);

        internal static HashSet<(Guid Id, bool Disabled)> Connected(Func<string, bool> isDisabled)
            => new HashSet<(Guid, bool)>(ReadRecords().Where(adapter => !IsGone(adapter.InstanceId))
                .Select(adapter => (adapter.Id, isDisabled(adapter.InstanceId))));

        public static RemovedAdapter? Find(Guid id) => List().FirstOrDefault(adapter => adapter.Id == id);

        /// <summary>
        ///     Uninstalls the non-present device as Device Manager does. That removes the driver key together with the
        ///     device entry, so Windows sets the adapter up again if it is ever reconnected.
        /// </summary>
        public static void Remove(RemovedAdapter adapter)
        {
            // It may have been plugged back in since it was listed.
            if (!IsGone(adapter.InstanceId))
                throw new InvalidOperationException("Only a physically removed adapter can be cleaned up.");
            var error = RemoveDevice(adapter.InstanceId);
            if (error != 0)
                throw new InvalidOperationException($"Windows could not remove the adapter's records (error 0x{error:X8}).");
            if (ReadRecords().Any(row => row.Id == adapter.Id))
                throw new InvalidOperationException("Windows kept the adapter's records. Restart the computer and try again.");
        }

        private static IReadOnlyList<RemovedAdapter> ReadRecordsNative()
        {
            var result = new List<RemovedAdapter>();
            using var drivers = Registry.LocalMachine.OpenSubKey(ClassKey);
            foreach (var child in drivers?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                try
                {
                    if (child.Length != 4 || !int.TryParse(child, out _)) continue;
                    using var driver = drivers!.OpenSubKey(child);
                    if (!Guid.TryParse(driver?.GetValue("NetCfgInstanceId") as string, out var id)) continue;
                    using var connection = Registry.LocalMachine.OpenSubKey($@"{NetworkKey}\{id:B}\Connection");
                    var instance = connection?.GetValue("PnpInstanceId") as string ?? driver!.GetValue("DeviceInstanceID") as string;
                    if (string.IsNullOrWhiteSpace(instance) || instance!.StartsWith(@"ROOT\KDNIC\", StringComparison.OrdinalIgnoreCase)) continue;
                    // The device entry must point back at this driver key, so one record cannot name another device.
                    using var device = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instance}");
                    if (!string.Equals(device?.GetValue("Driver") as string, $@"{NetClass}\{child}", StringComparison.OrdinalIgnoreCase)) continue;
                    var description = device!.GetValue("FriendlyName") as string ?? driver!.GetValue("DriverDesc") as string ?? string.Empty;
                    result.Add(new RemovedAdapter(id, connection?.GetValue("Name") as string ?? description, description, instance));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException)
                {
                    // The class key's Properties child and some drivers are closed to ordinary users.
                    Diagnostics.Debug("removed_adapter_record_unavailable", ("message", ex.Message));
                }
            }

            return result;
        }

        private static bool IsGoneNative(string instanceId)
        {
            const uint normal = 0, phantom = 1, noSuchDevNode = 0x0D;
            return CM_Locate_DevNodeW(out _, instanceId, normal) == noSuchDevNode
                && CM_Locate_DevNodeW(out _, instanceId, phantom) == 0;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
    }
}
