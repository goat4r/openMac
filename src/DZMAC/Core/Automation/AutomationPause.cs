using System;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace Dzmac.Core.Automation
{
    internal enum PauseMode { None, OneHour, UntilRestart, UntilResumed }

    internal sealed class PauseStatus
    {
        public PauseStatus(PauseMode mode, DateTime? untilUtc = null)
        {
            Mode = mode;
            UntilUtc = untilUtc;
        }

        public PauseMode Mode { get; }
        public DateTime? UntilUtc { get; }
        public bool IsPaused => Mode != PauseMode.None;
        public string Description => Mode switch
        {
            PauseMode.OneHour => $"Paused until {UntilUtc!.Value.ToLocalTime():g}",
            PauseMode.UntilRestart => "Paused until Windows restarts",
            PauseMode.UntilResumed => "Paused until resumed",
            _ => "Automation is not paused",
        };
    }

    /// <summary>
    /// A pause is independent of the configuration and the agent's heartbeat. Updating either
    /// of those files must never clear a pause set from another window or the command line.
    /// </summary>
    internal static class AutomationPause
    {
        internal static string PausePath => Path.Combine(AutomationStore.Folder, "automation.pause");
        private static readonly PauseStatus Active = new PauseStatus(PauseMode.None);

        public static PauseStatus GetStatus() => Read(DateTime.UtcNow, () => SessionId(false));

        public static PauseStatus Set(PauseMode mode) => Set(mode, DateTime.UtcNow, () => SessionId(true));

        internal static PauseStatus Set(PauseMode mode, DateTime now, Func<Guid> boot)
            => AutomationStore.WithWriteLock(() => Write(mode, now, boot));

        private static PauseStatus Write(PauseMode mode, DateTime now, Func<Guid> boot)
        {
            if (mode == PauseMode.None)
            {
                File.Delete(PausePath);
                return Active;
            }

            DateTime? until = mode == PauseMode.OneHour ? now.AddHours(1) : (DateTime?)null;
            var value = mode switch
            {
                PauseMode.OneHour => until!.Value.ToString("O", CultureInfo.InvariantCulture),
                PauseMode.UntilRestart => boot().ToString("D"),
                PauseMode.UntilResumed => "indefinite",
                _ => throw new ArgumentOutOfRangeException(nameof(mode)),
            };
            AutomationStore.WriteAtomic(PausePath, value);
            return new PauseStatus(mode, until);
        }

        internal static PauseStatus Read(DateTime now, Func<Guid> boot)
        {
            string value;
            try
            {
                value = AutomationStore.ReadText(PausePath, 128);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                return Active;
            }

            // Reading an expired marker never deletes it. A newer pause may have replaced it by then.
            if (value == "indefinite") return new PauseStatus(PauseMode.UntilResumed);
            if (Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty)
                return id == boot() ? new PauseStatus(PauseMode.UntilRestart) : Active;
            if (DateTime.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)
                && until.Kind == DateTimeKind.Utc)
                return now < until ? new PauseStatus(PauseMode.OneHour, until) : Active;

            throw new InvalidDataException("The pause record is damaged. Automation is blocked. Use Resume to clear it.");
        }

        // Windows can reuse the boot environment GUID across full restarts. A volatile
        // registry key is shared with SYSTEM and disappears when Windows unloads the hive.
        // Only the elevated pause writer creates the token, under the store write lock.
        internal static Func<bool, Guid> SessionId { get; set; } = WindowsSessionId;

        private static Guid WindowsSessionId(bool create)
        {
            const string path = @"SOFTWARE\OpenMAC.AutomationSession";
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = create
                ? machine.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile)
                : machine.OpenSubKey(path);
            if (key == null && !create) return Guid.Empty;
            if (key == null) throw new IOException("Windows could not create a restart marker.");

            if (Guid.TryParseExact(key.GetValue("Id") as string, "D", out var id) && id != Guid.Empty)
                return id;
            if (!create) throw new InvalidDataException("The restart marker is damaged. Use Resume to clear the pause.");

            id = Guid.NewGuid();
            key.SetValue("Id", id.ToString("D"), RegistryValueKind.String);
            return id;
        }
    }
}
