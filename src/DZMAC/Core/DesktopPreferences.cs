using System;
using System.IO;
using System.Security;

namespace Dzmac.Core
{
    // Keep OpenMAC-only switches outside the legacy binary settings format.
    // Both executables use this path even when installed in different directories.
    internal sealed class DesktopPreferences
    {
        internal bool AllAdapters { get; set; } = true;
        internal bool CheckConnection { get; set; } = true;
        internal bool DarkMode { get; set; }

        internal static DesktopPreferences Read(string settingsPath, bool allAdapters = true)
        {
            var defaults = new DesktopPreferences { AllAdapters = allAdapters };
            try
            {
                var path = settingsPath + ".options";
                if (!File.Exists(path)) return defaults;
                var text = File.ReadAllLines(path);
                // Two-line files from older versions retain the original light appearance.
                if ((text.Length == 2 || text.Length == 3) && bool.TryParse(text[0], out var all) && bool.TryParse(text[1], out var check))
                {
                    return new DesktopPreferences
                    {
                        AllAdapters = all, CheckConnection = check,
                        DarkMode = text.Length == 3 && bool.TryParse(text[2], out var dark) && dark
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
                File.WriteAllLines(temp, new[] { AllAdapters.ToString(), CheckConnection.ToString(), DarkMode.ToString() });
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }
}
