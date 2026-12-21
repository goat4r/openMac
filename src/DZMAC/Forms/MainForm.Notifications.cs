using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private readonly AgentNotifier _notifier = new AgentNotifier(DateTime.UtcNow);
        private ChangeRecord? _lastRead;
        private NotificationLevel _notificationLevel;
        private FileSystemWatcher? _historyWatcher;
        private bool _readingHistory;
        private bool _readAgain;
        private IReadOnlyList<DesktopAdapter> _trayAdapters = Array.Empty<DesktopAdapter>();
        private IReadOnlyList<AddressRule> _trayRules = Array.Empty<AddressRule>();

        private void ConfigureBackgroundNotifications()
        {
            TryRefresh("history_cursor_failed", () => _lastRead = ChangeHistory.Read(1).FirstOrDefault());
            _notificationLevel = DesktopPreferences.Read(_preferencesPath).Notifications;
            ConfigureQuickActions();
            Load += (_, _) =>
            {
                var options = _tmacMenu!.MenuItems.Cast<MenuItem>().First(item => ReferenceEquals(item.Tag, OptionsMenu));
                options.MenuItems.Add(NotificationOptions(_notificationLevel, level =>
                {
                    _notificationLevel = level;
                    _notifier.ClearPending();
                    SaveDesktopPreferences();
                }));

                var timer = new Timer(components) { Interval = 30000 };
                timer.Tick += (_, _) => PollHistory();
                timer.Start();
                PollHistory();
            };
        }

        internal static MenuItem NotificationOptions(NotificationLevel level, Action<NotificationLevel> save)
        {
            var menu = new MenuItem("&Notifications");
            void Add(string label, NotificationLevel choice)
            {
                var item = new MenuItem(label) { RadioCheck = true, Checked = level == choice };
                item.Click += (_, _) =>
                {
                    if (item.Checked) return;
                    foreach (MenuItem entry in menu.MenuItems) entry.Checked = entry == item;
                    save(choice);
                };
                menu.MenuItems.Add(item);
            }
            Add("Off", NotificationLevel.Off);
            Add("Errors only", NotificationLevel.ErrorsOnly);
            Add("All", NotificationLevel.All);
            return menu;
        }

        private void WatchHistory()
        {
            if (_historyWatcher != null || !Directory.Exists(ChangeHistory.Folder)) return;
            var watcher = new FileSystemWatcher(ChangeHistory.Folder, "*.json*") { SynchronizingObject = this };
            void Changed(object sender, FileSystemEventArgs e) => TryRefresh("history_change_failed", () =>
            {
                if (string.Equals(e.FullPath, ChangeHistory.HistoryPath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(e.FullPath, AutomationStore.ConfigPath, StringComparison.OrdinalIgnoreCase)) PollHistory();
            });
            watcher.Created += Changed;
            watcher.Changed += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, e) =>
            {
                _historyWatcher = null;
                Diagnostics.Warning("history_watch_failed", null, ("exception", e.GetException()?.GetType().Name));
                TryRefresh("history_watch_dispose_failed", watcher.Dispose);
            };
            try
            {
                watcher.EnableRaisingEvents = true;
                components!.Add(watcher);
                _historyWatcher = watcher;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        private async void PollHistory()
        {
            if (IsDisposed || Disposing) return;
            if (_readingHistory)
            {
                _readAgain = true;
                return;
            }
            _readingHistory = true;
            try
            {
                TryRefresh("history_watch_failed", WatchHistory);
                do
                {
                    _readAgain = false;
                    var (history, rules) = await Task.Run(async () =>
                        (ChangeHistory.ReadAfter(_lastRead), await TrayActions.LoadRulesAsync(_trayRules)));
                    if (IsDisposed || Disposing) return;
                    _trayRules = rules;
                    UpdateTrayTooltip();
                    if (history.Count > 0)
                    {
                        _lastRead = history[0];
                        RefreshToolsUndo();
                    }
                    foreach (var notice in _notifier.Collect(history, _notificationLevel, DateTime.UtcNow,
                        row => TrayActions.RuleName(row, _trayAdapters, _trayRules)))
                    {
                        TryRefresh("history_balloon_failed", () =>
                            _notificationArea.Notify(notice.Text, () => ShowHistory(notice.Record)));
                    }
                    if (_notifier.ExternalChange && !AddressBusy) await RefreshConnectionsBackground();
                } while (_readAgain && !IsDisposed && !Disposing);
            }
            catch (Exception ex) { Diagnostics.Warning("history_notification_failed", null, ("exception", ex.GetType().Name)); }
            finally { _readingHistory = false; }
        }

        private static void TryRefresh(string eventName, Action refresh)
        {
            try { refresh(); }
            catch (Exception ex) { Diagnostics.Warning(eventName, null, ("exception", ex.GetType().Name)); }
        }

        private void RefreshTrayAdapters()
        {
            _trayAdapters = Array.Empty<DesktopAdapter>();
            TryRefresh("tray_adapters_refresh_failed", () => _trayAdapters = ReadTrayAdapters(NetworkConnections!));
            UpdateTrayTooltip();
            RefreshToolsUndo();
        }

        internal static IReadOnlyList<DesktopAdapter> ReadTrayAdapters(IEnumerable<NetworkConnection> connections)
        {
            var adapters = new List<DesktopAdapter>();
            foreach (var row in connections)
            {
                try
                {
                    adapters.Add(DesktopAdapter.Read(row.Adapter, row.Enabled, row.Adapter.ReadObservedMacAddress()));
                }
                catch (Exception ex)
                {
                    Diagnostics.Warning("tray_adapter_read_failed", null, ("adapter", row.Name), ("exception", ex.GetType().Name));
                }
            }
            return adapters;
        }

        private void UpdateTrayTooltip() =>
            TryRefresh("tray_tooltip_failed", () => _notificationArea.SetTooltip(TrayActions.Tooltip(_trayAdapters, _trayRules)));
    }
}
