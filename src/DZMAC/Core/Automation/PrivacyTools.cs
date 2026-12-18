using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Dzmac.Core.Automation
{
    /// <summary>What OpenMAC changed, kept so it can be put back: the old computer name and the old DHCPv6 identifier.</summary>
    internal sealed class PrivacyBackup
    {
        public string? HostName { get; set; }

        public DateTime? HostNameChangedUtc { get; set; }

        public string? DuidHex { get; set; }

        public DateTime? DuidResetUtc { get; set; }

        public static string Path_ => System.IO.Path.Combine(AutomationStore.Folder, "privacy.json");

        public static PrivacyBackup Load()
        {
            try
            {
                if (!File.Exists(Path_))
                {
                    return new PrivacyBackup();
                }

                var root = new JavaScriptSerializer { MaxJsonLength = 64 * 1024, RecursionLimit = 4 }
                    .DeserializeObject(File.ReadAllText(Path_, Encoding.UTF8)) as IDictionary<string, object>;
                return root is null ? new PrivacyBackup() : new PrivacyBackup
                {
                    HostName = root.TryGetValue("hostName", out var host) ? host as string : null,
                    HostNameChangedUtc = Date(root, "hostNameChanged"),
                    DuidHex = root.TryGetValue("duidHex", out var duid) ? duid as string : null,
                    DuidResetUtc = Date(root, "duidReset"),
                };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                Diagnostics.Warning("privacy_backup_unreadable", ex.Message);
                return new PrivacyBackup();
            }
        }

        public void Save()
        {
            SecureDirectory.Ensure(AutomationStore.Folder);
            var root = new Dictionary<string, object?>
            {
                ["hostName"] = HostName,
                ["hostNameChanged"] = HostNameChangedUtc?.ToString("o", CultureInfo.InvariantCulture),
                ["duidHex"] = DuidHex,
                ["duidReset"] = DuidResetUtc?.ToString("o", CultureInfo.InvariantCulture),
            };
            File.WriteAllText(Path_, new JavaScriptSerializer().Serialize(root), new UTF8Encoding(false));
        }

        private static DateTime? Date(IDictionary<string, object> source, string key)
            => source.TryGetValue(key, out var value) && value is string text
               && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : (DateTime?)null;
    }

    /// <summary>
    ///     The things that still identify a computer after its MAC address changed: the computer name that goes out in
    ///     DHCP requests and the DHCPv6 client identifier (DUID), which on Windows is built from a hardware address.
    /// </summary>
    internal static class PrivacyTools
    {
        private const string DuidKey = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters";
        private const string DuidValue = "Dhcpv6DUID";
        private const string ComputerNameKey = @"SYSTEM\CurrentControlSet\Control\ComputerName";
        private const int ComputerNamePhysicalDnsHostname = 5;
        private const string NameCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        /// <summary>The DNS host name with its own capitals (the NetBIOS name Windows derives from it is upper case).</summary>
        public static string CurrentHostName()
        {
            try
            {
                var name = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().HostName;
                return string.IsNullOrEmpty(name) ? Environment.MachineName : name;
            }
            catch (System.Net.NetworkInformation.NetworkInformationException)
            {
                return Environment.MachineName;
            }
        }

        /// <summary>The name Windows will use after the next restart when it differs from the running one.</summary>
        public static string? PendingHostName()
        {
            try
            {
                using var active = Registry.LocalMachine.OpenSubKey(ComputerNameKey + @"\ActiveComputerName");
                using var pending = Registry.LocalMachine.OpenSubKey(ComputerNameKey + @"\ComputerName");
                var running = active?.GetValue("ComputerName") as string;
                var next = pending?.GetValue("ComputerName") as string;
                return next != null && !string.Equals(running, next, StringComparison.OrdinalIgnoreCase) ? next : null;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return null;
            }
        }

        public static bool IsDomainJoined()
        {
            try
            {
                if (NetGetJoinInformation(null, out var name, out var status) != 0)
                {
                    return false;
                }

                NetApiBufferFree(name);
                return status == 3;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Checks a computer name: 1 to 15 letters, digits or hyphens, not starting or ending with a hyphen, not all digits. Capitals are kept.</summary>
        public static string ValidateHostName(string? name)
        {
            var value = (name ?? string.Empty).Trim();
            if (!Regex.IsMatch(value, @"^[A-Za-z0-9]([A-Za-z0-9\-]{0,13}[A-Za-z0-9])?$", RegexOptions.CultureInvariant) || value.All(char.IsDigit))
            {
                throw new FormatException("A computer name is 1 to 15 letters, digits or hyphens (not at the ends), and not only digits.");
            }

            return value;
        }

        /// <summary>A name shaped like the ones Windows picks itself: DESKTOP-XXXXXXX or LAPTOP-XXXXXXXX.</summary>
        public static string RandomHostName(string? style)
        {
            var laptop = string.Equals(style, "laptop", StringComparison.OrdinalIgnoreCase);
            if (style != null && !laptop && !string.Equals(style, "desktop", StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException("A name style is desktop or laptop.");
            }

            var prefix = laptop ? "LAPTOP-" : "DESKTOP-";
            var builder = new StringBuilder(prefix);
            for (var i = prefix.Length; i < 15; i++)
            {
                builder.Append(NameCharacters[SecureRandom.Next(NameCharacters.Length)]);
            }

            return builder.ToString();
        }

        /// <summary>Sets the computer name. Windows uses it after the next restart. The old name is kept for <c>restore</c>.</summary>
        public static void SetHostName(string name)
        {
            var valid = ValidateHostName(name);
            if (IsDomainJoined())
            {
                throw new AppException("This computer is joined to a domain. Changing its name would break that membership, so OpenMAC will not do it.");
            }

            var backup = PrivacyBackup.Load();
            backup.HostName ??= CurrentHostName();
            backup.HostNameChangedUtc = DateTime.UtcNow;
            backup.Save();
            if (!SetComputerNameExW(ComputerNamePhysicalDnsHostname, valid))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            Diagnostics.Info("privacy_change", ("what", "computer name"));
        }

        public static string? ReadDuidHex()
        {
            using var key = Registry.LocalMachine.OpenSubKey(DuidKey);
            return key?.GetValue(DuidValue) is byte[] bytes ? ToHex(bytes) : null;
        }

        /// <summary>A sentence about what the identifier is built from.</summary>
        public static string DescribeDuid(string hex)
        {
            var bytes = FromHex(hex);
            if (bytes.Length < 2)
            {
                return "unreadable";
            }

            var type = (bytes[0] << 8) | bytes[1];
            switch (type)
            {
                case 1 when bytes.Length >= 14:
                    return "type 1 (link-layer address and time): contains the hardware address " + Mac(bytes, 8) + ", which is the MAC address the adapter had when Windows created it";
                case 3 when bytes.Length >= 10:
                    return "type 3 (link-layer address): contains the hardware address " + Mac(bytes, 4);
                case 2:
                    return "type 2 (vendor number)";
                case 4:
                    return "type 4 (random UUID)";
                default:
                    return "type " + type;
            }
        }

        /// <summary>Removes the identifier after saving it. Windows makes a new one the next time its DHCPv6 client starts (restart Windows).</summary>
        public static bool ResetDuid()
        {
            using var key = Registry.LocalMachine.OpenSubKey(DuidKey, writable: true)
                ?? throw new AppException("The IPv6 settings key was not found.");
            if (!(key.GetValue(DuidValue) is byte[] bytes))
            {
                return false;
            }

            var backup = PrivacyBackup.Load();
            backup.DuidHex ??= ToHex(bytes);
            backup.DuidResetUtc = DateTime.UtcNow;
            backup.Save();
            key.DeleteValue(DuidValue, throwOnMissingValue: false);
            Diagnostics.Info("privacy_change", ("what", "DHCPv6 identifier reset"));
            return true;
        }

        /// <summary>Writes back the identifier saved before the last reset.</summary>
        public static bool RestoreDuid()
        {
            var backup = PrivacyBackup.Load();
            if (string.IsNullOrEmpty(backup.DuidHex))
            {
                return false;
            }

            using var key = Registry.LocalMachine.OpenSubKey(DuidKey, writable: true)
                ?? throw new AppException("The IPv6 settings key was not found.");
            key.SetValue(DuidValue, FromHex(backup.DuidHex!), RegistryValueKind.Binary);
            backup.DuidHex = null;
            backup.Save();
            Diagnostics.Info("privacy_change", ("what", "DHCPv6 identifier restored"));
            return true;
        }

        public static string? SavedHostName() => PrivacyBackup.Load().HostName;

        public static void ForgetSavedHostName()
        {
            var backup = PrivacyBackup.Load();
            backup.HostName = null;
            backup.Save();
        }

        public static IReadOnlyList<string> Ipv6HardeningCommands { get; } = new[]
        {
            "interface ipv6 set global randomizeidentifiers=enabled",
            "interface ipv6 set privacy state=enabled",
        };

        /// <summary>Turns on random IPv6 interface identifiers and temporary addresses (Windows' defaults, which some tools switch off).</summary>
        public static IReadOnlyList<string> HardenIpv6()
        {
            var lines = new List<string>();
            foreach (var arguments in Ipv6HardeningCommands)
            {
                var code = RunNetsh(arguments, out var output);
                if (code != 0)
                {
                    throw new AppException($"netsh {arguments} failed ({code}): {output.Trim()}");
                }

                lines.Add("netsh " + arguments);
            }

            Diagnostics.Info("privacy_change", ("what", "IPv6 privacy enabled"));
            return lines;
        }

        private static int RunNetsh(string arguments, out string output)
        {
            using var process = Process.Start(new ProcessStartInfo("netsh.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }) ?? throw new AppException("netsh.exe could not be started.");
            var text = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                try
                {
                    process.Kill();
                }
                catch (InvalidOperationException)
                {
                }

                throw new TimeoutException("netsh did not finish in 15 seconds.");
            }

            output = text.Result;
            return process.ExitCode;
        }

        internal static string ToHex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

        internal static byte[] FromHex(string hex)
        {
            if (hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit))
            {
                throw new FormatException("The saved identifier is not valid hexadecimal.");
            }

            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }

        private static string Mac(byte[] bytes, int offset)
            => string.Join("-", bytes.Skip(offset).Take(6).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetComputerNameExW(int nameType, string name);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetGetJoinInformation(string? server, out IntPtr name, out int status);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);
    }
}
