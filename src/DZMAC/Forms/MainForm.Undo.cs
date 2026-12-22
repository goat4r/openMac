using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private MenuItem? _toolsUndo;
        private HistoryWindow? _historyWindow;
        private bool AddressBusy => _changingMac || _isRefreshing || _changingAdapterState || _changingIpSettings || _applyingPreset;

        private MenuItem UndoCommand(string source)
        {
            var item = new MenuItem("&Undo last change") { Enabled = false };
            if (source == "gui")
            {
                _toolsUndo = item;
                item.Shortcut = Shortcut.CtrlZ;
                item.ShowShortcut = true;
            }
            item.Click += async (_, _) =>
            {
                if (item.Tag is AddressPlan plan) await ApplyAddressAsync(this, plan, source);
            };
            return item;
        }

        private void RefreshToolsUndo() => TryRefresh("tools_undo_refresh_failed", () =>
        {
            if (_toolsUndo == null) return;
            _toolsUndo.Enabled = false;
            SetUndoPlan(_toolsUndo, UndoHistory(), _changingMac || _changingAdapterState || _changingIpSettings || _applyingPreset);
        });

        private bool StillCurrent(DesktopAdapter shown)
        {
            var connection = NetworkConnections?.FirstOrDefault(c =>
                Guid.TryParse(c.ConfigId, out var id) && id == shown.Id);
            return connection != null && connection.Enabled && connection.CanConfigure &&
                Equals(connection.Adapter.GetLiveLinkAddress(), shown.Current);
        }

        private static IReadOnlyList<ChangeRecord> UndoHistory()
        {
            const int batch = 32;
            var recent = ChangeHistory.Read(batch);
            return recent.Count < batch || UndoPlanner.Latest(recent) != null ? recent : ChangeHistory.Read(int.MaxValue);
        }

        private void RefreshUndo(MenuItem item) => TryRefresh("undo_menu_refresh_failed", () =>
        {
            item.Enabled = false;
            using var gate = OperationLock.Acquire(TimeSpan.Zero);
            SetUndoPlan(item, UndoHistory(), AddressBusy || gate == null, StillCurrent);
        });

        private void SetUndoPlan(MenuItem item, IReadOnlyList<ChangeRecord> history, bool busy, Func<DesktopAdapter, bool>? stillCurrent = null)
        {
            var (plan, reason) = UndoPlanner.Plan(history, _trayAdapters, busy, stillCurrent);
            item.Tag = plan;
            item.Enabled = plan != null;
            item.Text = reason == UndoPlanner.Changed ? "&Undo last change (address changed — see Change history)" : "&Undo last change";
        }

        private void ConfigureQuickActions()
        {
            var random = new MenuItem("&New random address");
            var undo = UndoCommand("tray");
            _notificationArea.AddQuickActions(random, undo, () =>
            {
                RefreshUndo(undo);
                PopulateRandomMenu(random, _trayAdapters, !AddressBusy && _isVendorListReady, StillCurrent, RandomFromTrayAsync);
            });
        }

        internal static void PopulateRandomMenu(MenuItem menu, IEnumerable<DesktopAdapter> adapters, bool available,
            Func<DesktopAdapter, bool> stillCurrent, Func<DesktopAdapter, Task> choose) => TryRefresh("tray_random_menu_failed", () =>
        {
            menu.Enabled = false;
            while (menu.MenuItems.Count != 0) menu.MenuItems[0].Dispose();
            foreach (var adapter in adapters)
            {
                if (!adapter.CanRandomize || !adapter.CheckCurrent(stillCurrent)) continue;
                var text = adapter.Name.Replace("&", "&&") + " " + adapter.Address;
                menu.MenuItems.Add(text, async (_, _) => await choose(adapter));
            }
            menu.Enabled = available && menu.MenuItems.Count > 0;
        });

        private async Task RandomFromTrayAsync(DesktopAdapter adapter)
        {
            try
            {
                if (AddressBusy || !adapter.CanRandomize || !ConfirmAddress(this, TrayActions.RandomQuestion(adapter))) return;
                var plan = TrayActions.Random(adapter, _vm.GetRandom().Oui, ZeroTwoCheckBox!.Checked);
                await ApplyAddressAsync(this, plan, "tray");
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
        }

        private static bool ConfirmAddress(Form owner, string question)
        {
            if (SupportInfo.HotspotWarning() is { } warning) question += "\r\n\r\n" + warning;
            return AppMessageBox.Show(owner, question, "OpenMAC", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private async Task ApplyAddressAsync(Form owner, AddressPlan plan, string source)
        {
            try
            {
                if (plan.Action != "random" && !ConfirmAddress(owner, plan.Question)) return;
                if (AddressBusy)
                {
                    AppMessageBox.Show(owner, UndoPlanner.Busy, "OpenMAC");
                    return;
                }
                _changingMac = true;
                try
                {
                    UpdateSelectionState();
                    var protect = _protectConnection.Checked;
                    var result = await Task.Run(() => DesktopAddressChange.Apply(plan, source, protect, ConfirmChange));
                    if (IsDisposed) return;
                    if (result.Success && source == "tray")
                    {
                        TryRefresh("tray_result_notification_failed", () =>
                        {
                            var record = UndoPlanner.FindResult(plan, source, ChangeHistory.Read(int.MaxValue));
                            _notificationArea.Notify(result.Message, () => ShowHistory(record));
                        });
                    }
                    else
                    {
                        AppMessageBox.Show(owner, DesktopAddressChange.ResultText(plan.Adapter, result), "OpenMAC", MessageBoxButtons.OK,
                            result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }
                }
                finally
                {
                    _changingMac = false;
                    if (!IsDisposed) await RefreshConnectionsBackground();
                }
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, owner); }
        }

        private void ShowHistory(ChangeRecord? record)
        {
            if (IsDisposed || Disposing) return;
            try
            {
                if (_historyWindow != null)
                {
                    _historyWindow.Reload(ChangeHistory.Read(int.MaxValue), _trayAdapters, record);
                    _historyWindow.Activate();
                    return;
                }
                if (!Visible || WindowState == FormWindowState.Minimized) _notificationArea.RestoreWindow();
                using var window = new HistoryWindow(ChangeHistory.Read(int.MaxValue), _trayAdapters, record) { Icon = Icon };
                _historyWindow = window;
                window.Reuse = async plan =>
                {
                    await ApplyAddressAsync(window, plan, "gui");
                    if (!window.IsDisposed) window.Reload(ChangeHistory.Read(int.MaxValue), _trayAdapters);
                };
                try { window.ShowDialog(this); }
                finally { _historyWindow = null; }
            }
            catch (Exception ex) { if (!IsDisposed) AppError.Show(ex, this); }
        }
    }
}
