using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dzmac.Core.Automation
{
    internal static class SupportInfo
    {
        // Load WinRT on demand so older versions of Windows can still use the desktop and console.
        internal static string? NativeTetheringState(Func<string, Type?> resolveType)
        {
            const string connectivity = "Windows.Networking.Connectivity";
            const string operators = "Windows.Networking.NetworkOperators";
            try
            {
                var network = resolveType($"{connectivity}.NetworkInformation, {connectivity}, ContentType=WindowsRuntime");
                var manager = resolveType($"{operators}.NetworkOperatorTetheringManager, {operators}, ContentType=WindowsRuntime");
                var profile = network?.GetMethod("GetInternetConnectionProfile")?.Invoke(null, null);
                if (profile == null || manager == null) return null;
                var factory = manager.GetMethods().FirstOrDefault(m => m.Name == "CreateFromConnectionProfile"
                    && m.IsStatic && m.GetParameters().Length == 1);
                var instance = factory?.Invoke(null, new[] { profile });
                return instance == null ? null : manager.GetProperty("TetheringOperationalState")?.GetValue(instance)?.ToString();
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is COMException || ex is TypeLoadException || ex is BadImageFormatException ||
                ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                ex is MemberAccessException || ex is System.Security.SecurityException || ex is ArgumentException)
            {
                Diagnostics.Debug("hotspot_unavailable", ("detail", ex.GetBaseException().Message));
                return null;
            }
        }

        internal static (string State, string Message, bool Warn) DescribeHotspot(string? native, Func<bool> direct)
        {
            switch (native)
            {
                case "On": return ("on", "Mobile Hotspot is on. Restarting an adapter can disconnect clients.", true);
                case "Off": return ("off", "Mobile Hotspot is off for the current internet profile.", false);
                case "InTransition": return ("transition", "Mobile Hotspot is changing state. Restarting an adapter can disconnect clients.", true);
                default:
                    return direct()
                        ? ("unavailable", "Mobile Hotspot status unavailable. Wi-Fi Direct is active and may be used for casting or tethering.", true)
                        : ("unavailable", "Mobile Hotspot status unavailable. No active Wi-Fi Direct interface detected.", false);
            }
        }

        private static bool HasDirectInterface()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Any(i => i.OperationalStatus == OperationalStatus.Up &&
                    i.Description.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch (NetworkInformationException ex)
            {
                Diagnostics.Debug("wifi_direct_unavailable", ("detail", ex.Message));
                return false;
            }
        }

        internal static (string State, string Message, bool Warn) ReadHotspot()
            => DescribeHotspot(NativeTetheringState(Type.GetType), HasDirectInterface);

        public static string HotspotStatus() => ReadHotspot().Message;

        public static string? HotspotWarning()
        {
            var status = ReadHotspot();
            return status.Warn ? status.Message : null;
        }

        public static string PrivacyStatus()
        {
            try
            {
                using var search = new ManagementObjectSearcher(@"root\StandardCimv2",
                    "SELECT UseTemporaryAddresses, RandomizeIdentifiers FROM MSFT_NetIPv6Protocol");
                using var results = search.Get();
                foreach (ManagementObject row in results)
                {
                    using (row)
                    {
                        return $"IPv6 UseTemporaryAddresses = {row["UseTemporaryAddresses"]}, RandomizeIdentifiers = {row["RandomizeIdentifiers"]}";
                    }
                }
            }
            catch (Exception ex) when (ex is ManagementException || ex is UnauthorizedAccessException ||
                ex is System.Runtime.InteropServices.COMException)
            {
                Diagnostics.Debug("ipv6_status_unavailable", ("detail", ex.Message));
            }
            return "IPv6 privacy settings unavailable.";
        }

        private static void AppendRecentEvents(StringBuilder text)
        {
            text.AppendLine().AppendLine("Recent OpenMAC application events (UTC, level, event ID)");
            try
            {
                var query = new EventLogQuery("Application", PathType.LogName, "*[System[Provider[@Name='dzmac']]]")
                    { ReverseDirection = true };
                using var reader = new EventLogReader(query);
                for (var count = 0; count < 10; count++)
                {
                    using var entry = reader.ReadEvent();
                    if (entry == null)
                    {
                        if (count == 0) text.AppendLine("No matching events.");
                        break;
                    }
                    // Event text and properties can include adapter names, addresses and local paths.
                    text.AppendLine($"{entry.TimeCreated?.ToUniversalTime():u}  level {entry.Level}  ID {entry.Id}");
                }
            }
            catch (Exception ex) when (ex is EventLogException || ex is UnauthorizedAccessException ||
                ex is System.Security.SecurityException || ex is NotSupportedException || ex is System.ComponentModel.Win32Exception)
            {
                text.AppendLine("Application log unavailable.");
            }
        }

        public static string Create(IEnumerable<NetworkAdapter> adapters)
        {
            var text = new StringBuilder();
            text.AppendLine($"OpenMAC {AppIdentity.VersionText} | Windows {Environment.OSVersion.Version} | {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}");
            text.AppendLine(HotspotStatus());
            text.AppendLine(PrivacyStatus());
            foreach (var a in adapters)
            {
                var probe = AdapterCapabilities.Probe(a);
                text.AppendLine().AppendLine($"{a.DeviceDescription} | {probe?.Kind} | {a.LinkStatus}");
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(a.DriverRegistryKey);
                    text.AppendLine($"Driver {key?.GetValue("ProviderName")} {key?.GetValue("DriverVersion")} {key?.GetValue("DriverDate")}");
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException ||
                    ex is System.IO.IOException || ex is ArgumentException)
                {
                    text.AppendLine("Driver details unavailable.");
                }
                if (probe != null)
                {
                    text.AppendLine($"Ndi NetworkAddress = {probe.DriverOffersNetworkAddress}, Windows random addresses = {probe.WindowsRandomAddresses}");
                    text.AppendLine(probe.Summary);
                }
            }
            text.AppendLine().AppendLine("Recent operations (addresses, connection names and messages omitted)");
            foreach (var record in ChangeHistory.Read(10))
            {
                var action = record.Action is "change" or "random" or "restore" or "preset" or "rollback" ? record.Action : "other";
                var code = record.Code is "ok" or "pending_restart" or "not_applied" or "hw_locked" or "timeout"
                    or "access_denied" or "state_change_failed" or "still_changed" or "unconfirmed" or "failed"
                    or "not_found" or "invalid_input" ? record.Code : "unknown";
                text.AppendLine($"{record.Time:u} {action} {code}");
            }
            AppendRecentEvents(text);
            return text.ToString();
        }
    }
}
