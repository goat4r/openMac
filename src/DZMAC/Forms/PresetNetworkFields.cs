using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    internal sealed class PresetNetworkFields
    {
        private readonly TpfPreset _seed;
        private readonly TpfNativeIpv4Settings _initialIpv4;
        private readonly TpfIpv6Settings _initialIpv6;
        private readonly TpfProxySettings _initialProxy;

        private readonly CheckBox _includeIpv4 = Choice("Include Internet Protocol v4", "IncludeIpv4");
        private readonly CheckBox _dhcpIpv4 = Choice("DHCPv4", "DhcpIpv4");
        private readonly IpList<(string Address, string Mask)>? _ipv4Addresses;
        private readonly IpList<(string Address, int Metric)>? _ipv4Gateways;
        private readonly IpList<string>? _ipv4Dns;

        private readonly CheckBox _includeIpv6 = Choice("Include Internet Protocol v6", "IncludeIpv6");
        private readonly CheckBox _dhcpIpv6 = Choice("DHCPv6", "DhcpIpv6");
        private readonly IpList<TpfIpv6Entry> _ipv6Addresses;
        private readonly IpList<TpfIpv6Entry> _ipv6Gateways;
        private readonly IpList<string> _ipv6Dns;

        private readonly CheckBox _includeProxy = Choice("Include Internet Explorer HTTP Proxy", "IncludeProxy");
        private readonly CheckBox _enableProxy = Choice("Enable Proxy", "EnableProxy");
        private readonly TextBox _server = new TextBox { Name = "ProxyServer", MaxLength = 253 };
        private readonly TextBox _port = new TextBox { Name = "ProxyPort", MaxLength = 5 };
        private readonly System.Collections.Generic.List<TmacIpPage> _pages = new();
        private Label? _serverLabel;
        private Label? _portLabel;

        /// <summary>The controls of one IP page, for the TMAC layout pass.</summary>
        internal sealed class TmacIpPage
        {
            public TmacIpPage(TabPage page, GroupBox parameters, GroupBox group, Control layout, CheckBox[] options, ListView[] lists, bool ipv6)
            {
                Page = page;
                Parameters = parameters;
                Group = group;
                Layout = layout;
                Options = options;
                Lists = lists;
                Ipv6 = ipv6;
            }

            public TabPage Page { get; }
            public GroupBox Parameters { get; }
            public GroupBox Group { get; }
            public Control Layout { get; }
            public CheckBox[] Options { get; }
            public ListView[] Lists { get; }
            public bool Ipv6 { get; }
        }

        internal System.Collections.Generic.IReadOnlyList<TmacIpPage> TmacPages => _pages;

        internal (CheckBox Include, CheckBox Enable, Label ServerLabel, TextBox Server, Label PortLabel, TextBox Port) TmacProxy
            => (_includeProxy, _enableProxy, _serverLabel!, _server, _portLabel!, _port);

        public PresetNetworkFields(TpfPreset preset, TabControl tabs, GroupBox proxyGroup, bool includeIpv4Tab)
        {
            _seed = preset;
            var native = preset.NativeRecord;
            _initialIpv4 = preset.EditedNativeIpv4 ?? (native is null ? new TpfNativeIpv4Settings() : TmacTpfLayout.ReadIpv4(native));
            _initialIpv6 = preset.EditedIpv6 ?? (native is null ? new TpfIpv6Settings() : TmacTpfLayout.ReadIpv6(native));
            _initialProxy = preset.EditedProxy ?? (native is null ? new TpfProxySettings() : TmacTpfLayout.ReadProxy(native));

            if (includeIpv4Tab)
            {
                _ipv4Addresses = new IpList<(string Address, string Mask)>(false, IpSetting.Address, _initialIpv4.Addresses,
                    value => new[] { value.Address, value.Mask }, dialog => (dialog.Address.ToString(), dialog.SubnetMask!));
                _ipv4Gateways = new IpList<(string Address, int Metric)>(false, IpSetting.Gateway, _initialIpv4.Gateways,
                    value => new[] { value.Address, value.Metric.ToString(CultureInfo.InvariantCulture) },
                    dialog => (dialog.Address.ToString(), dialog.Value));
                _ipv4Dns = new IpList<string>(false, IpSetting.DnsServer, _initialIpv4.Dns,
                    value => new[] { value }, dialog => dialog.Address.ToString());
                _includeIpv4.Checked = _initialIpv4.Included;
                _dhcpIpv4.Checked = _initialIpv4.UseDhcp;
                _pages.Add(AddIpPage(tabs, false, _includeIpv4, _dhcpIpv4, _ipv4Addresses, _ipv4Gateways, _ipv4Dns));
            }

            Func<IpEntryDialog, TpfIpv6Entry> readIpv6 = dialog => new TpfIpv6Entry(dialog.Address, dialog.Value);
            _ipv6Addresses = new IpList<TpfIpv6Entry>(true, IpSetting.Address, _initialIpv6.Addresses,
                value => new[] { Core.Reporting.TextNetworkReportBuilder.FormatIpv6Address(value.Address.ToString()),
                    value.Value.ToString(CultureInfo.InvariantCulture) }, readIpv6);
            _ipv6Gateways = new IpList<TpfIpv6Entry>(true, IpSetting.Gateway, _initialIpv6.Gateways,
                value => new[] { value.Address.ToString().ToUpperInvariant(), value.Value.ToString(CultureInfo.InvariantCulture) }, readIpv6);
            _ipv6Dns = new IpList<string>(true, IpSetting.DnsServer, _initialIpv6.Dns,
                value => new[] { value }, dialog => dialog.Address.ToString());
            _includeIpv6.Checked = _initialIpv6.Included;
            _dhcpIpv6.Checked = _initialIpv6.UseDhcp;
            _pages.Add(AddIpPage(tabs, true, _includeIpv6, _dhcpIpv6, _ipv6Addresses, _ipv6Gateways, _ipv6Dns));

            ConfigureProxy(proxyGroup);
        }

        public void ApplyEdits(TpfPreset preset)
        {
            var ipv4 = BuildIpv4Edit();
            var ipv6 = BuildIpv6Edit();
            var proxy = BuildProxyEdit();
            preset.EditedNativeIpv4 = ipv4;
            preset.EditedIpv6 = ipv6;
            preset.EditedProxy = proxy;
        }

        private TpfNativeIpv4Settings? BuildIpv4Edit()
        {
            if (_ipv4Addresses is null)
            {
                return _seed.EditedNativeIpv4;
            }

            var addresses = _ipv4Addresses.ReadEntries();
            var gateways = _ipv4Gateways!.ReadEntries();
            var dns = _ipv4Dns!.ReadEntries();
            if (_includeIpv4.Checked == _initialIpv4.Included && _dhcpIpv4.Checked == _initialIpv4.UseDhcp
                && SameEntries(addresses, _initialIpv4.Addresses) && SameEntries(gateways, _initialIpv4.Gateways)
                && SameEntries(dns, _initialIpv4.Dns))
            {
                return _seed.EditedNativeIpv4;
            }

            return new TpfNativeIpv4Settings
            {
                Included = _includeIpv4.Checked,
                UseDhcp = _dhcpIpv4.Checked,
                Addresses = addresses,
                Gateways = gateways,
                Dns = dns,
            };
        }

        private TpfIpv6Settings? BuildIpv6Edit()
        {
            var addresses = _ipv6Addresses.ReadEntries();
            var gateways = _ipv6Gateways.ReadEntries();
            var dns = _ipv6Dns.ReadEntries();
            if (_includeIpv6.Checked == _initialIpv6.Included && _dhcpIpv6.Checked == _initialIpv6.UseDhcp
                && SameEntries(addresses, _initialIpv6.Addresses) && SameEntries(gateways, _initialIpv6.Gateways)
                && SameEntries(dns, _initialIpv6.Dns))
            {
                return _seed.EditedIpv6;
            }

            return new TpfIpv6Settings
            {
                Included = _includeIpv6.Checked,
                UseDhcp = _dhcpIpv6.Checked,
                Addresses = addresses,
                Gateways = gateways,
                Dns = dns,
            };
        }

        private void ConfigureProxy(GroupBox proxyGroup)
        {
            foreach (Control child in proxyGroup.Controls.Cast<Control>().ToArray())
            {
                child.Dispose();
            }

            _includeProxy.Location = new Point(15, 21);
            _enableProxy.Location = new Point(248, 47);
            proxyGroup.Controls.AddRange(new Control[] { _includeProxy, _enableProxy });
            _serverLabel = AddField("Proxy Server:", _server, 70, 168);
            _portLabel = AddField("Port:", _port, 94, 56);
            ScaleNewControls(proxyGroup);
            _includeProxy.Checked = _initialProxy.Included;
            _enableProxy.Checked = _initialProxy.Enabled;
            _server.Text = _initialProxy.Server;
            _port.Text = FormatPort(_initialProxy.Port);
            _includeProxy.CheckedChanged += (_, _) => UpdateEnabled();
            _enableProxy.CheckedChanged += (_, _) => UpdateEnabled();
            UpdateEnabled();

            Label AddField(string caption, Control input, int top, int width)
            {
                var label = new Label { Text = caption, TextAlign = ContentAlignment.MiddleRight,
                    Bounds = new Rectangle(88, top, 152, 20) };
                input.AccessibleName = caption.TrimEnd(':');
                input.SetBounds(248, top, width, input.PreferredSize.Height);
                proxyGroup.Controls.AddRange(new[] { label, input });
                return label;
            }

            void UpdateEnabled()
            {
                _enableProxy.Enabled = _includeProxy.Checked;
                _server.Enabled = _port.Enabled = _includeProxy.Checked && _enableProxy.Checked;
            }
        }

        private TpfProxySettings? BuildProxyEdit()
        {
            if (_includeProxy.Checked == _initialProxy.Included && _enableProxy.Checked == _initialProxy.Enabled
                && _server.Text == _initialProxy.Server && _port.Text == FormatPort(_initialProxy.Port))
            {
                return _seed.EditedProxy;
            }

            var enabled = _includeProxy.Checked && _enableProxy.Checked;
            var host = _server.Text == _initialProxy.Server ? _initialProxy.Server : _server.Text.Trim();
            if ((enabled && host.Length == 0)
                || ((enabled || host != _initialProxy.Server) && host.Length > 0
                    && Uri.CheckHostName(host) == UriHostNameType.Unknown))
            {
                throw new FormatException("Enter a valid HTTP proxy host name or IP address.");
            }

            var port = _initialProxy.Port;
            var portText = _port.Text.Trim();
            if (portText != FormatPort(port))
            {
                port = 0;
                if (portText.Length > 0 && (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port)
                    || port < 1 || port > ushort.MaxValue))
                {
                    throw new FormatException("Enter a proxy port between 1 and 65535.");
                }
            }

            if (enabled && (port < 1 || port > ushort.MaxValue))
            {
                throw new FormatException("Enter a proxy port between 1 and 65535.");
            }

            return new TpfProxySettings { Included = _includeProxy.Checked, Enabled = _enableProxy.Checked, Server = host, Port = port };
        }

        private static TmacIpPage AddIpPage<TAddress, TGateway>(TabControl tabs, bool ipv6, CheckBox include, CheckBox dhcp,
            IpList<TAddress> addresses, IpList<TGateway> gateways, IpList<string> dns)
        {
            var version = ipv6 ? 6 : 4;
            var page = new TabPage($"Internet Protocol v{version}");
            page.Padding = new Padding(4, 3, 4, 3);
            var parameters = new GroupBox { Text = $"Internet Protocol v{version} Parameters", Dock = DockStyle.Fill };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 2,
                Padding = new Padding(8, 0, 4, 2), Margin = Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var options = new[] { include, dhcp, addresses.Option, gateways.Option, dns.Option };
            var choices = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            for (int i = 0; i < options.Length; i++)
            {
                options[i].Location = new Point(i == 0 ? 4 : 28, 5 + 24 * i);
                choices.Controls.Add(options[i]);
            }
            var group = new GroupBox { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var lists = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill,
                Padding = new Padding(4, 2, 4, 3), Margin = Padding.Empty };
            lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            lists.RowStyles.Add(new RowStyle(SizeType.Percent, 41));
            lists.RowStyles.Add(new RowStyle(SizeType.Percent, 29));
            lists.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            lists.Controls.Add(addresses.List, 0, 0);
            lists.Controls.Add(gateways.List, 0, 1);
            lists.Controls.Add(dns.List, 0, 2);
            group.Controls.Add(lists);
            layout.Controls.Add(choices, 0, 0);
            layout.Controls.Add(group, 1, 0);
            parameters.Controls.Add(layout);
            page.Controls.Add(parameters);
            tabs.TabPages.Add(page);
            ScaleNewControls(page, tabs.FindForm());

            foreach (var option in options)
            {
                option.CheckedChanged += (_, _) => RefreshEnabled();
            }
            RefreshEnabled();
            return new TmacIpPage(page, parameters, group, layout, options, new[] { addresses.List, gateways.List, dns.List }, ipv6);

            void RefreshEnabled()
            {
                var manual = include.Checked && !dhcp.Checked;
                dhcp.Enabled = include.Checked;
                addresses.SetAvailable(manual);
                gateways.SetAvailable(manual);
                dns.SetAvailable(include.Checked);
                // TMAC (VM, December 7): "[Not Selected]" until the protocol is included.
                var mode = !include.Checked ? "Not Selected" : dhcp.Checked ? $"DHCPv{version}" : ipv6 ? "Stateless" : "Static IP";
                group.Text = $"Internet Protocol v{version} [{mode}]";
            }
        }

        // The form has already scaled its designer controls before these controls are created.
        private static void ScaleNewControls(Control parent, Form? owner = null)
        {
            var dpi = (owner ?? parent.FindForm())?.CurrentAutoScaleDimensions ?? new SizeF(96, 96);
            var factor = new SizeF(dpi.Width / 96f, dpi.Height / 96f);
            if (factor.Width == 1f && factor.Height == 1f)
                return;
            foreach (Control child in parent.Controls)
                child.Scale(factor);
        }

        private static bool SameEntries<T>(T[]? left, T[]? right) =>
            left is null ? right is null : right is not null && left.SequenceEqual(right);

        private static CheckBox Choice(string text, string name) =>
            new CheckBox { Text = text, Name = name, AutoSize = true, Margin = new Padding(3, 2, 3, 2) };

        // TMAC shows "0" for a stored preset without a proxy port and an empty box for a new preset (VM, December 7).
        private string FormatPort(int port) => port == 0 && _seed.NativeRecord is null ? string.Empty : port.ToString(CultureInfo.InvariantCulture);

        private sealed class IpList<T>
        {
            private readonly bool _ipv6;
            private readonly IpSetting _setting;
            private readonly string _caption;
            private readonly Func<T, string[]> _toColumns;
            private readonly Func<IpEntryDialog, T> _readDialog;
            private readonly ListView _list;

            public IpList(bool ipv6, IpSetting setting, T[]? seed, Func<T, string[]> toColumns, Func<IpEntryDialog, T> readDialog)
            {
                _ipv6 = ipv6;
                _setting = setting;
                _toColumns = toColumns;
                _readDialog = readDialog;
                var family = ipv6 ? "IPv6" : "IPv4";
                _caption = setting == IpSetting.Address ? "IP Address" : setting == IpSetting.Gateway ? "Gateway" : "DNS Server";
                Option = Choice($"{family} {(setting == IpSetting.Address ? "Address" : _caption)}", $"Include{family}{setting}");

                _list = new ListView
                {
                    Name = $"{family}{setting}List",
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 0, 0, 6),
                    BorderStyle = BorderStyle.None,
                    View = View.Details,
                    GridLines = true,
                    FullRowSelect = true,
                    HideSelection = false,
                    MultiSelect = false,
                    HeaderStyle = ColumnHeaderStyle.Nonclickable,
                    UseCompatibleStateImageBehavior = false,
                };
                _list.Columns.Add(_caption);
                if (setting != IpSetting.DnsServer)
                {
                    _list.Columns.Add(setting == IpSetting.Gateway ? "Metric" : ipv6 ? "Prefix" : "Subnet Mask");
                }
                Option.Checked = seed is not null;
                foreach (var entry in seed ?? Array.Empty<T>())
                {
                    _list.Items.Add(CreateRow(entry));
                }
                _list.SizeChanged += (_, _) => IpListViewLayout.FitColumns(_list);
                _list.HandleCreated += (_, _) => _list.BeginInvoke(new MethodInvoker(ApplyHeaderStyle));
                _list.VisibleChanged += (_, _) =>
                {
                    if (_list.Visible && _list.IsHandleCreated)
                        _list.BeginInvoke(new MethodInvoker(UpdateListHeight));
                };
                ConfigureMenu();
                RefreshRows();
            }

            public CheckBox Option { get; }
            public ListView List => _list;
            private IntPtr HeaderWindow => SendMessage(_list.Handle, 0x101f, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER

            private void ApplyHeaderStyle()
            {
                if (!_list.IsHandleCreated)
                    return;
                if (!SystemInformation.HighContrast)
                {
                    SetWindowTheme(HeaderWindow, string.Empty, string.Empty);
                    // The common control computes its header bounds when it processes WM_SIZE.
                    var size = _list.ClientSize;
                    SendMessage(_list.Handle, 0x0005, IntPtr.Zero, new IntPtr((size.Height << 16) | size.Width));
                }
                UpdateListHeight();
            }

            public void SetAvailable(bool enabled)
            {
                Option.Enabled = enabled;
                _list.Enabled = enabled && Option.Checked;
                _list.GridLines = _list.Enabled && !DesktopTheme.IsStyled;
                _list.BackColor = DesktopTheme.IsStyled ? (_list.Enabled ? DesktopTheme.Field : DesktopTheme.Surface)
                    : SystemInformation.HighContrast
                    ? (_list.Enabled ? SystemColors.Window : SystemColors.Control)
                    : (_list.Enabled ? Color.White : Color.FromArgb(240, 240, 240));
                UpdateListHeight();
            }

            private void UpdateListHeight()
            {
                if (Equals(_list.Tag, MainForm.TmacFixedColumns))
                {
                    return; // placed at TMAC's fixed bounds
                }

                _list.Dock = _list.Enabled ? DockStyle.Fill : DockStyle.Top;
                if (_list.Enabled || !_list.IsHandleCreated)
                    return;
                if (GetClientRect(HeaderWindow, out var bounds) && bounds.Bottom > 0)
                    _list.Height = bounds.Bottom;
            }

            public T[]? ReadEntries() => Option.Checked
                ? _list.Items.Cast<ListViewItem>().Select(row => (T)row.Tag!).ToArray()
                : null;

            private void ConfigureMenu()
            {
                var noun = _setting == IpSetting.Address ? "IP" : _caption;
                // A native popup like TMAC's (see MainForm.IpContext): shown when the right button is released.
                var menu = new ThemedContextMenu();
                var add = new MenuItem($"&Add {noun}", (_, _) => Add());
                var remove = new MenuItem($"&Remove {noun}", (_, _) => Remove());
                var copy = new MenuItem($"&Copy {noun}", (_, _) => IpListViewLayout.CopySelection(_list));
                menu.MenuItems.AddRange(new[] { add, remove, new MenuItem("-"), copy });
                menu.Popup += (_, _) =>
                {
                    foreach (MenuItem item in menu.MenuItems)
                    {
                        item.Visible = _list.Enabled;
                    }

                    remove.Enabled = copy.Enabled = _list.SelectedItems.Count == 1;
                    add.Enabled = _list.Items.Count < short.MaxValue;
                };

                if (_setting == IpSetting.DnsServer)
                {
                    var up = new MenuItem("Move &Up", (_, _) => Move(-1));
                    var down = new MenuItem("Move &Down", (_, _) => Move(1));
                    menu.MenuItems.AddRange(new[] { new MenuItem("-"), up, down });
                    menu.Popup += (_, _) =>
                    {
                        var index = SelectedIndex;
                        up.Enabled = index > 0;
                        down.Enabled = index >= 0 && index < _list.Items.Count - 1;
                    };
                }

                _list.Disposed += (_, _) => menu.Dispose();
                _list.MouseDown += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right && _list.GetItemAt(e.X, e.Y) is { } item)
                    {
                        _list.SelectedIndices.Clear();
                        item.Selected = true;
                    }
                };
                _list.ContextMenu = menu;                _list.KeyDown += (_, e) =>
                {
                    if (e.KeyCode == Keys.Delete)
                    {
                        Remove();
                        e.SuppressKeyPress = true;
                    }
                    else if (e.Control && e.KeyCode == Keys.C)
                    {
                        IpListViewLayout.CopySelection(_list);
                        e.SuppressKeyPress = true;
                    }
                };
                _list.KeyPress += (_, e) =>
                {
                    if (_ipv6 ? Uri.IsHexDigit(e.KeyChar) || e.KeyChar == ':' : e.KeyChar >= '0' && e.KeyChar <= '9')
                    {
                        e.Handled = true;
                        Add(e.KeyChar.ToString());
                    }
                };
            }

            private int SelectedIndex => _list.SelectedIndices.Count == 1 ? _list.SelectedIndices[0] : -1;

            private ListViewItem CreateRow(T entry) => new ListViewItem(_toColumns(entry)) { Tag = entry };

            private void Add(string initialText = "")
            {
                if (!_list.Enabled || _list.Items.Count == short.MaxValue)
                {
                    return;
                }

                using var dialog = IpEntryDialog.ForPreset(_setting, _ipv6, initialText);
                if (TmacDialog.CenterOwnerOf(_list) is { } owner)
                {
                    dialog.CenteredOn(owner);
                }

                if (dialog.ShowDialog(_list.FindForm()) == DialogResult.OK)
                {
                    _list.Items.Add(CreateRow(_readDialog(dialog))).Selected = true;
                    RefreshRows();
                }
            }

            private void Remove()
            {
                if (SelectedIndex >= 0)
                {
                    _list.Items.RemoveAt(SelectedIndex);
                    RefreshRows();
                }
            }

            private void Move(int offset)
            {
                var index = SelectedIndex;
                var target = index + offset;
                if (index >= 0 && target >= 0 && target < _list.Items.Count)
                {
                    var item = _list.Items[index];
                    _list.Items.RemoveAt(index);
                    _list.Items.Insert(target, item);
                    item.Selected = true;
                    item.EnsureVisible();
                }
            }

            private void RefreshRows()
            {
                var column = _ipv6 && _setting == IpSetting.Address ? "Unicast IP Address"
                    : _ipv6 && _setting == IpSetting.Gateway ? "Gateway/Next Hop" : _caption;
                _list.Columns[0].Text = $"{column} ({_list.Items.Count})";
                IpListViewLayout.FitColumns(_list);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HeaderBounds { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool GetClientRect(IntPtr window, out HeaderBounds bounds);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetWindowTheme(IntPtr window, string app, string subIdList);
    }
}
