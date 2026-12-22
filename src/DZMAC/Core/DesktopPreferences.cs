using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;

namespace Dzmac.Core
{
    internal enum NotificationLevel { ErrorsOnly, Off, All }

    // Keep OpenMAC-only switches outside the legacy binary settings format.
    // Both executables use this path even when installed in different directories.
    internal sealed class DesktopPreferences
    {
        internal bool AllAdapters { get; set; } = true;
        internal bool CheckConnection { get; set; } = true;
        internal bool DarkMode { get; set; }
        internal NotificationLevel Notifications { get; set; } = NotificationLevel.ErrorsOnly;

        // The console also accepts free-form vendor names. Only store styles the menu can select.
        internal const string DefaultRandomStyle = "vendor";
        internal static readonly IReadOnlyList<string> RandomStyles = new[] { DefaultRandomStyle, "keep-vendor", "laa" }
            .Concat(MacGenerator.Brands.Keys.Select(key => "brand:" + key)).ToArray();

        private string _randomStyle = DefaultRandomStyle;
        internal string RandomStyle
        {
            get => _randomStyle;
            set
            {
                var style = value.Trim().ToLowerInvariant();
                _randomStyle = RandomStyles.Contains(style) ? style : DefaultRandomStyle;
            }
        }

        internal static DesktopPreferences Read(string settingsPath, bool allAdapters = true)
        {
            var defaults = new DesktopPreferences { AllAdapters = allAdapters };
            try
            {
                var path = settingsPath + ".options";
                if (!File.Exists(path)) return defaults;
                var text = File.ReadAllLines(path);
                // Two-line files from older versions retain the original light appearance.
                if (text.Length is >= 2 and <= 5 && bool.TryParse(text[0], out var all) && bool.TryParse(text[1], out var check))
                {
                    return new DesktopPreferences
                    {
                        AllAdapters = all, CheckConnection = check,
                        DarkMode = text.Length >= 3 && bool.TryParse(text[2], out var dark) && dark,
                        Notifications = text.Length >= 4 && Enum.TryParse<NotificationLevel>(text[3], out var level)
                            && Enum.IsDefined(typeof(NotificationLevel), level) ? level : NotificationLevel.ErrorsOnly,
                        RandomStyle = text.Length == 5 ? text[4] : DefaultRandomStyle
                    };
                }
                Diagnostics.Warning("preferences_invalid", "Invalid desktop preferences. Using defaults.");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                Diagnostics.Warning("preferences_unavailable", ex.Message);
            }
            return defaults;
        }

        internal void Save(string settingsPath)
        {
            var path = Path.GetFullPath(settingsPath) + ".options";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, new[] { AllAdapters.ToString(), CheckConnection.ToString(), DarkMode.ToString(),
                    Notifications.ToString(), RandomStyle });
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }
}
