using System;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Dzmac.Core;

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

        /// <summary>
        ///     tmacv6.set beside the executable. A missing file gives TMAC's first-run defaults (all five flags set). An
        ///     unreadable one shows Settings.ReadFrom's error; whether TMAC then continues is undetermined (spec 10.2/13.10),
        ///     so this build continues with the defaults.
        /// </summary>
        internal static TmacSettings LoadPreferences(string path, IUserPrompt? prompt = null)
        {
            if (File.Exists(path))
            {
                try
                {
                    return TmacSettings.Load(path);
                }
                catch (Exception ex) when (IsPreferencesFileError(ex) || ex is EndOfStreamException)
                {
                    AppError.Show(prompt ?? new MessageBoxPrompt(),
                        new AppException("The OpenMAC settings file is damaged or from an unsupported version. Default settings are used.", ex));
                }
            }

            return new TmacSettings(automaticUpdatesEnabled: true, showTrayIcon: true, animateTrayIcon: true,
                checkFileAssociation: true, showSpeedInKBytes: true);
        }

        // TMAC's Options menu (A8:78151-78164): six items. Separator positions are unverified (spec 1.6).
        private void ConfigureOptionsMenu()
        {
            _checkFileAssociationItem = new ToolStripMenuItem("Startup &File Association Check") { CheckOnClick = true };
            _importTmacSettingsItem = new ToolStripMenuItem("Import &TMAC Settings...", null, (_, _) => ImportPreferences());
            _checkFileAssociationItem.CheckedChanged += (_, _) => SavePreferencesFromMenu();
            OptionsMenu!.DropDownItems.AddRange(new ToolStripItem[]
            {
                new ToolStripMenuItem("Internet Explorer HTTP &Proxy", null, (_, _) => EditWindowsProxy()),
                _automaticUpdatesItem, _showTrayIconItem, _animateTrayIconItem, _checkFileAssociationItem,
                ShowSpeedInKBytesPerSecItem!, ShowAllAdaptersItem!, _importTmacSettingsItem,
            });
        }

        private void AddStartupOption(MenuItem options)
        {
            var startup = new MenuItem("Start with &Windows");
            void RefreshStartup()
            {
                try
                {
                    startup.Checked = DesktopStartup.Enabled;
                    startup.Enabled = true;
                }
                catch (Exception ex) when (IsPreferencesFileError(ex))
                {
                    startup.Enabled = false;
                    Diagnostics.Warning("preferences_unavailable", ex.Message);
                }
            }
            startup.Click += (_, _) =>
            {
                try
                {
                    var enable = !DesktopStartup.Enabled;
                    if (enable && AppMessageBox.Show(this,
                        $"Open OpenMAC when {Environment.UserName} signs in?\r\n\r\nWindows may ask for administrator approval each time. This does not install the automation agent.",
                        "Start with Windows", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                        return;
                    DesktopStartup.Set(enable);
                }
                catch (Exception ex) when (IsPreferencesFileError(ex)) { AppError.Show(ex, this); }
                finally { RefreshStartup(); }
            };
            options.MenuItems.Add(startup);
            options.Popup += (_, _) => RefreshStartup();
            RefreshStartup();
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
            _preferences = updated;
            try
            {
                updated.Save(_preferencesPath);
            }
            catch (Exception ex) when (IsPreferencesFileError(ex))
            {
                AppError.Show(ex, this);
            }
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
            await CheckForUpdateAsync(manual: false);
        }

        /// <summary>Advances the next automatic check by the stored interval.</summary>
        private void SaveUpdateCheck(DateTime checkedAt)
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

        private ToolStripMenuItem? _importTmacSettingsItem;

        /// <summary>Options > Import TMAC Settings: copies a TMAC 6 tmacv6.set into OpenMAC's settings.</summary>
        private void ImportPreferences()
        {
            const string title = "Import TMAC Settings";
            var path = TmacFileDialog.Open(this, title, "TMAC Settings (*.set)|*.set", "set");
            if (path is null)
            {
                return;
            }

            try
            {
                var imported = TmacSettings.Load(path);
                imported.Save(_preferencesPath);
                _preferences = imported;
                BindPreferences();
                AppMessageBox.Show(this, "The TMAC settings were imported.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) when (IsPreferencesFileError(ex) || ex is EndOfStreamException)
            {
                AppMessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static bool IsPreferencesFileError(Exception ex)
            => ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SecurityException;
    }
}
