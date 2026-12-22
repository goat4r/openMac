using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private bool CanEditLiveIp => _selected?.CanConfigure == true && !_isRefreshing && !_changingIpSettings && !_applyingPreset;

        private void ConfigureIpContextMenus()
        {
            components ??= new Container();
            ConfigureIpContextMenu(Ipv4AddressListView!, IpSetting.Address, "IP", ipv6: false);
            ConfigureIpContextMenu(Ipv4GatewayListView!, IpSetting.Gateway, "Gateway", ipv6: false);
            ConfigureIpContextMenu(Ipv4DnsListView!, IpSetting.DnsServer, "DNS Server", ipv6: false);
            ConfigureIpContextMenu(Ipv6AddressListView!, IpSetting.Address, "IP", ipv6: true);
            ConfigureIpContextMenu(Ipv6GatewayListView!, IpSetting.Gateway, "Gateway", ipv6: true);
            ConfigureIpContextMenu(Ipv6DnsListView!, IpSetting.DnsServer, "DNS Server", ipv6: true);
        }

        private void ConfigureIpContextMenu(ListView list, IpSetting setting, string noun, bool ipv6)
        {
            list.SizeChanged += (_, _) => IpListViewLayout.FitColumns(list);
            IpListViewLayout.FitColumns(list);

            // TMAC pops up a native menu (VB6 PopupMenu) at the cursor when the right button is released: Add, Remove, a
            // separator and Copy, without shortcut text (VM, December 7). A right click on an empty row keeps the selection.
            var menu = new ThemedContextMenu();
            var add = new MenuItem($"&Add {noun}", async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.Add, ipv6));
            var remove = new MenuItem($"&Remove {noun}", async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.Remove, ipv6));
            var copy = new MenuItem($"&Copy {noun}", (_, _) => IpListViewLayout.CopySelection(list));
            menu.MenuItems.AddRange(new[] { add, remove, new MenuItem("-"), copy });
            menu.Popup += (_, _) =>
            {
                // No menu while the connection cannot be edited: a popup without visible items does not open.
                foreach (MenuItem item in menu.MenuItems)
                {
                    item.Visible = CanEditLiveIp;
                }

                remove.Enabled = SelectedIpEntry(list, ipv6) is not null;
                copy.Enabled = list.SelectedItems.Count == 1;
            };
            if (setting == IpSetting.DnsServer)
            {
                var up = new MenuItem("Move &Up", async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.MoveUp, ipv6));
                var down = new MenuItem("Move &Down", async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.MoveDown, ipv6));
                menu.MenuItems.AddRange(new[] { new MenuItem("-"), up, down });
                menu.Popup += (_, _) =>
                {
                    var item = SelectedIpEntry(list, ipv6);
                    up.Enabled = item is not null && list.SelectedIndices[0] > 0;
                    down.Enabled = item is not null && list.SelectedIndices[0] < list.Items.Count - 1;
                };
            }
            list.Disposed += (_, _) => menu.Dispose();
            list.MouseDown += (_, args) =>
            {
                if (args.Button == MouseButtons.Right && list.GetItemAt(args.X, args.Y) is { } item)
                {
                    list.SelectedIndices.Clear();
                    item.Selected = true;
                    item.Focused = true;
                }
            };
            list.ContextMenu = menu;            list.KeyDown += async (_, args) =>
            {
                if (args.Control && args.KeyCode == Keys.C && list.SelectedItems.Count == 1)
                {
                    args.SuppressKeyPress = true;
                    IpListViewLayout.CopySelection(list);
                    return;
                }

                if (args.KeyCode == Keys.Delete && CanEditLiveIp && SelectedIpEntry(list, ipv6) is not null)
                {
                    args.SuppressKeyPress = true;
                    await EditIpEntryAsync(list, setting, IpEdit.Remove, ipv6);
                }
            };
            list.KeyPress += async (_, args) =>
            {
                if (CanEditLiveIp && (ipv6 ? Uri.IsHexDigit(args.KeyChar) || args.KeyChar == ':' : args.KeyChar >= '0' && args.KeyChar <= '9'))
                {
                    args.Handled = true;
                    await EditIpEntryAsync(list, setting, IpEdit.Add, ipv6, args.KeyChar.ToString());
                }
            };
        }

        /// <summary>TMAC's IP frame user controls, which its IP dialogs are centred on (VM, December 7).</summary>
        private Rectangle IpFrameOwner(bool ipv6)
            => RectangleToScreen(ipv6 ? new Rectangle(244, 128, 349, 292) : new Rectangle(12, 128, 241, 292));

        private static IPAddress? SelectedIpEntry(ListView list, bool ipv6)
        {
            return list.SelectedItems.Count == 1 && IPAddress.TryParse(list.SelectedItems[0].Text, out var address)
                && address.AddressFamily == (ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork) ? address : null;
        }

        private async Task EditIpEntryAsync(ListView list, IpSetting setting, IpEdit edit, bool ipv6, string initialText = "")
        {
            var connection = _selected;
            if (!CanEditLiveIp || connection is null)
            {
                return;
            }

            var address = SelectedIpEntry(list, ipv6);
            var value = 0;
            if (edit == IpEdit.Add)
            {
                using var dialog = new IpEntryDialog(setting, ipv6, initialText).CenteredOn(IpFrameOwner(ipv6));
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                address = dialog.Address;
                value = dialog.Value;
            }
            if (address is null)
            {
                return;
            }

            if (edit == IpEdit.Remove)
            {
                // TMAC asks through frmRemove; Add and Move Up/Down ask nothing further.
                using var remove = new RemoveIpDialog(setting, ipv6).CenteredOn(IpFrameOwner(ipv6));
                if (remove.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
            }

            await ApplyDirectIpEditAsync(edit.ToString(), () =>
                Ipv6PresetPlan.ReadAdapterAndPlanEdit(connection.ConfigId, setting, edit, address, value, ipv6));
        }


        private async Task ApplyDirectIpEditAsync(string title, Func<Ipv6PresetPlan> prepare)
        {
            _changingIpSettings = true;
            _presetApplyButton!.Enabled = false;
            UpdatePresetNetworkActions();
            try
            {
                _ = await Task.Run(async () =>
                {
                    var plan = prepare();
                    await plan.ApplyAsync().ConfigureAwait(false);
                    return plan.Count != 0;
                });
            }
            catch (Exception ex)
            {
                AppError.Show(ex, this);
            }

            finally
            {
                _changingIpSettings = false;
                _presetApplyButton.Enabled = true;
                _ = RefreshConnectionsBackground();
                UpdatePresetNetworkActions();
            }
        }
    }
}
