using System;
using System.ComponentModel;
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
            _dhcpv6Menu.DropDownItems.Insert(0, new ToolStripMenuItem("Enable DHCPv6...", null,
                async (_, _) => await ChangeDhcpv6ModeAsync(enabled: true)));
            _dhcpv6Menu.DropDownItems.Insert(1, new ToolStripMenuItem("Disable DHCPv6...", null,
                async (_, _) => await ChangeDhcpv6ModeAsync(enabled: false)));
            _dhcpv6Menu.DropDownItems.Insert(2, new ToolStripSeparator());
        }

        private void ConfigureIpContextMenu(ListView list, IpSetting setting, string noun, bool ipv6)
        {
            list.SizeChanged += (_, _) => IpListViewLayout.FitColumns(list);
            IpListViewLayout.FitColumns(list);

            var menu = new ContextMenuStrip(components);
            var add = new ToolStripMenuItem($"&Add {noun}", null,
                async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.Add, ipv6));
            var remove = new ToolStripMenuItem($"&Remove {noun}", null,
                async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.Remove, ipv6))
            {
                ShortcutKeyDisplayString = "Del",
            };
            var copy = new ToolStripMenuItem($"&Copy {noun}", null, (_, _) => IpListViewLayout.CopySelection(list));
            menu.Items.AddRange(new ToolStripItem[] { add, remove, new ToolStripSeparator(), copy });
            menu.Opening += (_, args) =>
            {
                args.Cancel = !CanEditLiveIp;
                remove.Enabled = SelectedIpEntry(list, ipv6) is not null;
                copy.Enabled = list.SelectedItems.Count == 1;
            };
            if (setting == IpSetting.DnsServer)
            {
                var up = new ToolStripMenuItem("Move &Up", null,
                    async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.MoveUp, ipv6));
                var down = new ToolStripMenuItem("Move &Down", null,
                    async (_, _) => await EditIpEntryAsync(list, setting, IpEdit.MoveDown, ipv6));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.AddRange(new ToolStripItem[] { up, down });
                menu.Opening += (_, _) =>
                {
                    var item = SelectedIpEntry(list, ipv6);
                    up.Enabled = item is not null && list.SelectedIndices[0] > 0;
                    down.Enabled = item is not null && list.SelectedIndices[0] < list.Items.Count - 1;
                };
            }
            list.ContextMenuStrip = menu;
            list.MouseDown += (_, args) =>
            {
                if (args.Button == MouseButtons.Right)
                {
                    var item = list.GetItemAt(args.X, args.Y);
                    list.SelectedIndices.Clear();
                    if (item is not null)
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }
                }
            };
            list.KeyDown += async (_, args) =>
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
                using var dialog = new IpEntryDialog(setting, ipv6, initialText);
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

            var noun = setting switch
            {
                IpSetting.Address => "address",
                IpSetting.Gateway => "gateway",
                _ => "DNS server",
            };
            var title = $"IPv{(ipv6 ? "6" : "4")} {noun}";
            var action = edit switch
            {
                IpEdit.Add => "Add",
                IpEdit.Remove => "Remove",
                _ => "Reorder",
            };
            var detail = $"{action} {title} {address} on '{connection.Name}'?";
            if (setting == IpSetting.DnsServer)
            {
                detail += $"{Environment.NewLine}{Environment.NewLine}This saves the resulting DNS order as manual adapter settings.";
            }
            if (MessageBox.Show(this, detail, $"{action} {title}", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            await ApplyDirectIpEditAsync($"{action} {title}", () =>
                Ipv6PresetPlan.ReadAdapterAndPlanEdit(connection.ConfigId, setting, edit, address, value, ipv6));
        }

        private async Task ChangeDhcpv6ModeAsync(bool enabled)
        {
            var connection = _selected;
            if (!CanEditLiveIp || connection is null)
            {
                return;
            }

            var title = enabled ? "Enable DHCPv6" : "Disable DHCPv6";
            if (MessageBox.Show(this, $"{title} on '{connection.Name}'?", title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            await ApplyDirectIpEditAsync(title, () => Ipv6PresetPlan.ReadAdapterAndPlanDhcpMode(connection.ConfigId, enabled));
        }

        private async Task ApplyDirectIpEditAsync(string title, Func<Ipv6PresetPlan> prepare)
        {
            _changingIpSettings = true;
            _presetApplyButton!.Enabled = false;
            UpdatePresetNetworkActions();
            try
            {
                MainStatusBar!.Text = $"{title}...";
                var changed = await Task.Run(async () =>
                {
                    var plan = prepare();
                    await plan.ApplyAsync().ConfigureAwait(false);
                    return plan.Count != 0;
                });
                MainStatusBar.Text = changed ? $"{title} completed." : "No adapter settings changed.";
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is NetworkInformationException
                || ex is Win32Exception || ex is InvalidDataException || ex is ManagementException || ex is UnauthorizedAccessException)
            {
                MainStatusBar!.Text = $"{title} failed.";
                MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
