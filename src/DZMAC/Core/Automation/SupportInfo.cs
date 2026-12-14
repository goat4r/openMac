using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Win32;

namespace Dzmac.Core.Automation
{
    internal static class SupportInfo
    {
        public static bool PossibleHotspot()
            => NetworkInterface.GetAllNetworkInterfaces().Any(i => i.OperationalStatus == OperationalStatus.Up &&
                i.Description.IndexOf("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) >= 0);

        public static string HotspotStatus() => PossibleHotspot()
            ? "An active Wi-Fi Direct interface may be serving Mobile Hotspot. Restarting an adapter can disconnect clients."
            : "No active Wi-Fi Direct interface detected. This does not rule out Internet Connection Sharing.";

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
            return text.ToString();
        }
    }
}
