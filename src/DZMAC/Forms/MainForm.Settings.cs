using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Properties;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly string _preferencesPath;
        private TmacSettings _preferences;
        private bool _bindingPreferences = true;
        private ToolStripMenuItem _showTrayIconItem = null!;
        private ToolStripMenuItem _animateTrayIconItem = null!;
        private ToolStripMenuItem _automaticUpdatesItem = null!;
        private ToolStripMenuItem _checkFileAssociationItem = null!;
        private Timer _automaticUpdateTimer = null!;

        private static TmacSettings LoadPreferences(string path)
        {
            if (File.Exists(path))
            {
                try
                {
                    return TmacSettings.Load(path);
                }
                catch (Exception ex) when (IsPreferencesFileError(ex))
                {
                    Diagnostics.Warning("tmac_preferences_load_failed", ex.Message);
                }
            }

            var previous = Settings.Default;
            return new TmacSettings(previous.CheckForUpdatesAtStartup, previous.ShowNotificationAreaIcon,
                previous.ShowTrayTraffic, checkFileAssociation: true, previous.ShowSpeedInKBytesPerSec);
        }

        private void ConfigureOptionsMenu()
        {
            _checkFileAssociationItem = new ToolStripMenuItem("Startup &File Association Check") { CheckOnClick = true };
            _checkFileAssociationItem.CheckedChanged += (_, _) => SavePreferencesFromMenu();
            OptionsMenu!.DropDownItems.AddRange(new ToolStripItem[]
            {
                new ToolStripMenuItem("Internet Explorer HTTP &Proxy", null, (_, _) => EditWindowsProxy()),
                new ToolStripSeparator(),
                _automaticUpdatesItem, _showTrayIconItem, _animateTrayIconItem, _checkFileAssociationItem,
                ShowSpeedInKBytesPerSecItem!,
                new ToolStripSeparator(),
                NetworkConnectionsItem!, ShowAllAdaptersItem!,
                new ToolStripMenuItem("Import TMAC settings...", null, (_, _) => ImportPreferences())
            });
        }

        private void BindPreferences()
        {
            _bindingPreferences = true;
            try
            {
                _showTrayIconItem.Checked = _preferences.ShowTrayIcon;
                _animateTrayIconItem.Checked = _preferences.AnimateTrayIcon;
                _automaticUpdatesItem.Checked = _preferences.AutomaticUpdatesEnabled;
                _checkFileAssociationItem.Checked = _preferences.CheckFileAssociation;
                ShowSpeedInKBytesPerSecItem!.Checked = _preferences.ShowSpeedInKBytes;
            }
            finally
            {
                _bindingPreferences = false;
            }
        }

        private void SavePreferencesFromMenu()
        {
            if (_bindingPreferences)
            {
                return;
            }

            var updated = _preferences.WithPreferences(_automaticUpdatesItem.Checked, _showTrayIconItem.Checked,
                _animateTrayIconItem.Checked, _checkFileAssociationItem.Checked, ShowSpeedInKBytesPerSecItem!.Checked);
            try
            {
                updated.Save(_preferencesPath);
                _preferences = updated;
            }
            catch (Exception ex) when (IsPreferencesFileError(ex))
            {
                BindPreferences();
                MessageBox.Show(this, ex.Message, "OpenMAC settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ImportPreferences()
        {
            const string title = "Import TMAC settings";
            using var dialog = new OpenFileDialog
            {
                Title = title,
                Filter = "TMAC settings (*.set)|*.set",
                FileName = "tmacv6.set",
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                ImportPreferencesFile(dialog.FileName);
            }
            catch (Exception ex) when (IsPreferencesFileError(ex))
            {
                MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ImportPreferencesFile(string path)
        {
            var imported = TmacSettings.Load(path);
            imported.Save(_preferencesPath);
            _preferences = imported;
            BindPreferences();
            ResetAutomaticUpdateTimer();
            MainStatusBar!.Text = "Imported TMAC settings.";
        }

        private void ResetAutomaticUpdateTimer()
        {
            _automaticUpdateTimer.Enabled = _isStartupInitialized && _preferences.AutomaticUpdatesEnabled;
        }

        private async void AutomaticUpdateTimer_Tick(object? sender, EventArgs e)
        {
            if (IsDisposed || !CheckUpdateItem!.Enabled || !_preferences.IsAutomaticUpdateDue(DateTime.Now))
            {
                return;
            }

            _automaticUpdateTimer.Stop();
            await CheckForReleaseAsync(manual: false);
        }

        private void SaveNextUpdateCheck(DateTime checkedAt)
        {
            _preferences = _preferences.WithNextUpdateCheck(checkedAt);
            try
            {
                _preferences.Save(_preferencesPath);
            }
            catch (Exception ex) when (IsPreferencesFileError(ex))
            {
                Diagnostics.Warning("tmac_update_schedule_save_failed", ex.Message);
            }
        }

        private static bool IsPreferencesFileError(Exception ex)
            => ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SecurityException;
    }
}
