using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BrightIdeasSoftware;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC 6.0.7's main window as measured in the Windows 10 VM (December 7, geo-TMAC-*.txt): a fixed single-border
    ///     window centred on the screen, a native menu, classic controls in MS Sans Serif 8, and every control at TMAC's
    ///     client position. Coordinates below are TMAC client coordinates (below the menu bar).
    /// </summary>
    internal partial class MainForm
    {
        private MainMenu? _tmacMenu;
        private ListView? _presetView;
        private TmacTrafficReadout? _trafficView;
        private IntPtr _tmacListFont;
        private bool _syncingPresetView;
        private bool _presetViewShown;
        private Panel? _tmacTrafficPanel;
        private Label? _whyLabel;
        private TmacTabPainter? _tabPainter;
        private readonly List<TmacListPainter> _listPainters = new List<TmacListPainter>();

        private static readonly string[] BoldLabels = { "ConnectionLabel", "DeviceLabel", "HardwareIdLabel", "ConfigIdLabel", "Ipv4Label", "Ipv6Label", "OriginalMacLabel", "ActiveMacLabel" };

        private void ConfigureTmacAppearance()
        {
            SuspendLayout();
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BuildTmacMenu();
            Toolbar!.Visible = false;

            // Take the main list and the tabs out of the designer's table layout.
            ConnectionsGrid!.Parent = this;
            InfoTabs!.Parent = this;
            MainTableLayoutPanel!.Visible = false;
            ConnectionsGrid.Dock = DockStyle.None;
            InfoTabs.Dock = DockStyle.None;
            ConnectionsGrid.Bounds = new Rectangle(0, 0, 603, 97);
            InfoTabs.Bounds = new Rectangle(4, 104, 597, 324);
            ConnectionsGrid.BorderStyle = BorderStyle.Fixed3D;
            ConnectionsGrid.GridLines = true;
            ConnectionsGrid.FullRowSelect = true;
            ConnectionsGrid.UseAlternatingBackColors = false;
            ConnectionsGrid.HeaderStyle = ColumnHeaderStyle.Clickable;
            // TMAC's header is the native 17 px one; ObjectListView would size it from the GDI+ font.
            ConnectionsGrid.HeaderMaximumHeight = 17;
            // TMAC's first row starts right under the header; this list otherwise leaves a 2 px gap.
            ConnectionsGrid.HeaderRowOffset = -2;
            _tmacListFont = CreateFontW(-11, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "MS Sans Serif");
            ConnectionsGrid.NativeFontHandle = _tmacListFont;
            (ConnectionsGrid as ReferenceAdapterList)?.UseTmacAppearance(_tmacListFont);
            ConfigureRuleColumn();
            ConfigureAdapterMenu();
            ConnectionsGrid.BringToFront();
            InfoTabs.BringToFront();

            // Information: the designer's table layout holds containers TMAC places freely. The traffic chart and its
            // readout move to a plain panel because the designer's PerformancePanel is a table layout.
            _tmacTrafficPanel = new Panel { BackColor = SystemColors.Control };
            InformationPage!.Controls.Add(_tmacTrafficPanel);
            foreach (var group in new Control[] { ConnectionDetailsGroup!, ChangeMacAddressGroup!, _tmacTrafficPanel })
            {
                group.Parent = InformationPage;
                group.Dock = DockStyle.None;
                group.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                group.AutoSize = false;
                group.MinimumSize = Size.Empty;
            }
            _performanceGraphPanel!.Parent = _tmacTrafficPanel;
            tableLayoutPanel1!.Visible = false;

            // TMAC's "Why?" is a label in its raster font, blue and underlined.
            _whyLabel = new Label
            {
                Text = WikiLink!.Text, ForeColor = SystemInformation.HighContrast ? SystemColors.HotTrack : Color.Blue, Cursor = Cursors.Hand, FlatStyle = FlatStyle.System,
                AutoSize = false, UseMnemonic = false,
            };
            _whyLabel.Click += (_, _) => WikiLink_LinkClicked(WikiLink, new LinkLabelLinkClickedEventArgs(WikiLink.Links.Count > 0 ? WikiLink.Links[0] : new LinkLabel.Link()));
            ChangeMacAddressGroup!.Controls.Add(_whyLabel);
            ChangeMacAddressGroup.Controls.Add(_driverVerdict);
            ChangeMacAddressGroup.Controls.Add(_savedLink);
            _savedLink.LinkClicked += (_, _) => ShowSavedAddresses();
            ChangeMacAddressGroup.Controls.Add(_privateNetworkLink);
            _privateNetworkLink.LinkClicked += async (_, _) => await SavePrivateNetworkRuleAsync();
            WikiLink.Visible = false;
            ApplyReferenceFont(_whyLabel, underline: true);
            _tabPainter = new TmacTabPainter(InfoTabs!, _tmacListFont);

            // IP Address: one frame per protocol holding three lists; the designer's inner gateway/DNS frames go.
            foreach (var (frame, lists) in new[]
                     {
                         (Ipv4AddressGroupBox!, new[] { Ipv4AddressListView!, Ipv4GatewayListView!, Ipv4DnsListView! }),
                         (Ipv6AddressGroupBox!, new[] { Ipv6AddressListView!, Ipv6GatewayListView!, Ipv6DnsListView! }),
                     })
            {
                frame.Parent = IPAddressPage;
                frame.Dock = DockStyle.None;
                foreach (var list in lists)
                {
                    list.Parent = frame;
                    list.Dock = DockStyle.None;
                }
            }
            IpAddressLayoutPanel!.Visible = false;

            // Presets: TMAC's frame holds a "Presets" list view, the property list and four adjoining buttons.
            _presetsFrame!.Dock = DockStyle.None;
            foreach (var control in new Control[] { _presetPropertyListView!, _presetNewButton!, _presetEditButton!, _presetDeleteButton!, _presetApplyButton! })
            {
                control.Parent = _presetsFrame;
                control.Dock = DockStyle.None;
                control.Margin = Padding.Empty;
            }
            _presetListBox!.Parent = _presetsFrame;
            _presetListBox.Visible = false;
            PresetRootLayout!.Visible = false;
            _presetView = new ListView
            {
                View = View.Details, FullRowSelect = true, GridLines = true, MultiSelect = true, HideSelection = false,
                BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Clickable, LabelWrap = false,
            };
            _presetView.Columns.Add("Presets", 173);
            _presetView.SelectedIndexChanged += PresetView_SelectedIndexChanged;
            _presetView.DoubleClick += PresetEditButton_Click;
            _presetView.KeyDown += PresetListBox_KeyDown;
            _presetsFrame.Controls.Add(_presetView);
            _presetListBox.SelectedIndexChanged += (_, _) => MirrorPresetSelection();

            // Traffic: TMAC's readout under the chart, painted as measured.
            _trafficView = new TmacTrafficReadout { NativeFont = _tmacListFont };
            _tmacTrafficPanel.Controls.Add(_trafficView);
            _trafficView.BringToFront();
            PerformancePanel!.Visible = false;
            foreach (var label in new Control[] { _performanceReceivedLabel!, _performanceReceivedSpeedLabel!, _performanceSentLabel!, _performanceSentSpeedLabel! })
            {
                label.Visible = false;
            }
            SetTrafficRows("0 byte (0 bytes)", "0 B/s (0 bytes)", "0 byte (0 bytes)", "0 B/s (0 bytes)");

            ConfigureTmacLists();
            Ipv4Label!.Text = "TCP/IPv4:";
            Ipv6Label!.Text = "TCP/IPv6:";
            ApplyTmacControlStyle(this);
            ClientSize = new Size(605, 433);
            ResumeLayout(false);

            HandleCreated += (_, _) =>
            {
                PlaceTmacControls();
                // VB6 windows always show mnemonic underlines and focus rectangles (no keyboard-cue hiding).
                const int WM_CHANGEUISTATE = 0x0127, UIS_CLEAR = 2, UISF_HIDEFOCUS = 1, UISF_HIDEACCEL = 2;
                SendMessageW(Handle, WM_CHANGEUISTATE, new IntPtr(UIS_CLEAR | ((UISF_HIDEFOCUS | UISF_HIDEACCEL) << 16)), IntPtr.Zero);
            };
            ConnectionsGrid.HandleCreated += (_, _) => BeginInvoke(new Action(UseTmacListAppearance));
            Load += (_, _) =>
            {
                PlaceTmacControls();
                UseTmacListAppearance();
                // VB6 StartUpPosition 2 (CenterScreen) centres the window on the whole primary screen.
                var screen = Screen.PrimaryScreen.Bounds;
                Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + (screen.Height - Height) / 2);
            };
        }

        private void ConfigureTmacLists()
        {
            foreach (var (list, widths) in new (ListView List, int[] Widths)[]
                     {
                         (Ipv4AddressListView!, new[] { 93, 93 }), (Ipv4GatewayListView!, new[] { 140, 47 }), (Ipv4DnsListView!, new[] { 187 }),
                         (Ipv6AddressListView!, new[] { 267, 43 }), (Ipv6GatewayListView!, new[] { 263, 47 }), (Ipv6DnsListView!, new[] { 310 }),
                         (_presetPropertyListView!, new[] { 133, 193 }),
                     })
            {
                list.OwnerDraw = false;
                list.GridLines = true;
                list.FullRowSelect = true;
                list.HeaderStyle = ColumnHeaderStyle.Clickable;
                // TMAC's IP lists have no border (style 0x56000249); its preset property list has WS_BORDER.
                list.BorderStyle = list == _presetPropertyListView ? BorderStyle.FixedSingle : BorderStyle.None;
                list.BackColor = SystemColors.Window;
                list.ForeColor = SystemColors.WindowText;
                list.Tag = TmacFixedColumns;
                _listPainters.Add(new TmacListPainter(list, _tmacListFont, -1));
                for (var i = 0; i < widths.Length && i < list.Columns.Count; i++)
                {
                    list.Columns[i].Width = widths[i];
                }
            }

            _listPainters.Add(new TmacListPainter(_presetView!, _tmacListFont, -1));
            _presetPropertyListView!.HideSelection = true;
            _presetPropertyListView.MultiSelect = false;
        }

        internal const string TmacFixedColumns = "tmac-fixed-columns";



        private void PlaceTmacControls()
        {
            if (InfoTabs is null || !InfoTabs.IsHandleCreated)
            {
                return;
            }

            // A tab page's client origin in TMAC client coordinates.
            Point Page(TabPage page) => new Point(InfoTabs.Left + InfoTabs.DisplayRectangle.Left, InfoTabs.Top + InfoTabs.DisplayRectangle.Top);
            void At(Control control, TabPage page, int x, int y, int w, int h)
            {
                var origin = Page(page);
                control.Bounds = new Rectangle(x - origin.X, y - origin.Y, w, h);
            }

            At(ConnectionDetailsGroup!, InformationPage!, 12, 128, 581, 137);
            At(ChangeMacAddressGroup!, InformationPage!, 12, 268, 345, 152);
            At(_tmacTrafficPanel!, InformationPage!, 364, 273, 229, 146);
            At(Ipv4AddressGroupBox!, IPAddressPage!, 12, 128, 225, 292);
            At(Ipv6AddressGroupBox!, IPAddressPage!, 244, 128, 349, 292);
            At(_presetsFrame!, PresetsPage!, 12, 128, 581, 292);

            // Children of a frame: TMAC client coordinates minus the frame's.
            void In(Control control, int fx, int fy, int x, int y, int w, int h)
            {
                control.Dock = DockStyle.None;
                control.Bounds = new Rectangle(x - fx, y - fy, w, h);
            }

            // Connection Details (12,128): TMAC's value boxes are 19 px high; its right-aligned labels end at x = 92.
            foreach (var label in new[] { ConnectionLabel!, DeviceLabel!, HardwareIdLabel!, ConfigIdLabel!, Ipv4Label!, Ipv6Label! })
            {
                label.TextAlign = ContentAlignment.TopRight;
            }
            In(ConnectionLabel!, 12, 128, 18, 152, 74, 13);
            In(DeviceLabel!, 12, 128, 18, 172, 74, 13);
            In(HardwareIdLabel!, 12, 128, 18, 192, 74, 13);
            In(ConfigIdLabel!, 12, 128, 18, 212, 74, 13);
            In(ConnectionValueTextbox!, 12, 128, 97, 152, 233, 19);
            In(DeviceValueTextbox!, 12, 128, 97, 172, 233, 19);
            In(HardwareIdValueTextbox!, 12, 128, 97, 192, 233, 19);
            In(ConfigIdValueTextbox!, 12, 128, 97, 212, 233, 19);
            In(Ipv4Label!, 12, 128, 20, 240, 72, 13);
            In(Ipv4ValueTextbox!, 12, 128, 97, 240, 90, 13);
            In(Ipv6Label!, 12, 128, 186, 240, 78, 13);
            In(Ipv6ValueTextbox!, 12, 128, 270, 240, 60, 13);
            In(OriginalMacLabel!, 12, 128, 345, 152, 241, 13);
            In(OriginalMacValueTextbox!, 12, 128, 345, 168, 241, 19);
            In(OriginalMacVendorTextbox!, 12, 128, 345, 184, 241, 19);
            In(ActiveMacLabel!, 12, 128, 345, 208, 241, 13);
            In(ActiveMacValueTextbox!, 12, 128, 345, 224, 241, 19);
            In(ActiveMacVendorTextbox!, 12, 128, 345, 240, 241, 19);

            // Change MAC Address (12,268).
            In(macTextBox!, 12, 268, 20, 285, 184, 20);
            In(RandomMacButton!, 12, 268, 204, 285, 145, 20);
            In(VendorComboBox!, 12, 268, 20, 307, 329, 21);
            In(AutoStartCheckBox!, 12, 268, 20, 330, 329, 16);
            In(PersistentAddressCheckBox!, 12, 268, 20, 346, 225, 16);
            In(ZeroTwoCheckBox!, 12, 268, 20, 362, 241, 16);
            In(_whyLabel!, 12, 268, 224, 362, 28, 13);
            _whyLabel!.BringToFront();
            In(ChangeMacButton!, 12, 268, 20, 378, 105, 20);
            In(RestoreMacButton!, 12, 268, 132, 378, 105, 20);
            In(_savedLink, 12, 268, 265, 346, 84, 16);
            In(_driverVerdict, 12, 268, 241, 378, 108, 20);
            In(_privateNetworkLink, 12, 268, 20, 400, 329, 16);
            macTextBox!.UseTmacLayout();

            // Traffic (364,273): the chart's visible part, then the readout list.
            In(_performanceGraphPanel!, 364, 273, 364, 273, 229, 88);
            In(_trafficView!, 364, 273, 364, 360, 229, 59);

            // IP Address frames (12,128) and (244,128).
            In(Ipv4AddressListView!, 12, 128, 20, 144, 209, 105);
            In(Ipv4GatewayListView!, 12, 128, 20, 256, 209, 73);
            In(Ipv4DnsListView!, 12, 128, 20, 336, 209, 73);
            In(Ipv6AddressListView!, 244, 128, 252, 144, 333, 105);
            In(Ipv6GatewayListView!, 244, 128, 252, 256, 333, 73);
            In(Ipv6DnsListView!, 244, 128, 252, 336, 333, 73);

            // Presets frame (12,128).
            In(_presetView!, 12, 128, 20, 144, 201, 233);
            In(_presetPropertyListView!, 12, 128, 228, 144, 353, 265);
            In(_presetNewButton!, 12, 128, 20, 384, 49, 25);
            In(_presetEditButton!, 12, 128, 68, 384, 49, 25);
            In(_presetDeleteButton!, 12, 128, 116, 384, 49, 25);
            In(_presetApplyButton!, 12, 128, 172, 384, 49, 25);
            // TMAC's z-order: Delete above Edit above Apply above New, which decides the edge shown where they overlap.
            foreach (var button in new Control[] { _presetNewButton!, _presetApplyButton!, _presetEditButton!, _presetDeleteButton! })
            {
                button.BringToFront();
            }
        }

        /// <summary>Classic, natively drawn controls with TMAC's raster font.</summary>
        private void ApplyTmacControlStyle(Control control)
        {
            switch (control)
            {
                case Label label when label is not LinkLabel:
                    label.FlatStyle = FlatStyle.System;
                    label.UseMnemonic = false;
                    label.AutoSize = false;
                    label.AutoEllipsis = false;
                    label.BackColor = SystemColors.Control;
                    break;
                case ButtonBase button:
                    button.FlatStyle = FlatStyle.System;
                    break;
                case GroupBox group:
                    group.FlatStyle = FlatStyle.System;
                    break;
                case TabControl tabs:
                    tabs.DrawMode = TabDrawMode.Normal;
                    break;
                case TextBox box when box.ReadOnly:
                    box.BorderStyle = BorderStyle.None;
                    box.BackColor = SystemColors.Control;
                    break;
            }

            if (control is not Form && control is not LinkLabel && control != _whyLabel)
            {
                ApplyReferenceFont(control, bold: Array.IndexOf(BoldLabels, control.Name) >= 0);
            }

            foreach (Control child in control.Controls)
            {
                ApplyTmacControlStyle(child);
            }
        }

        /// <summary>
        ///     ObjectListView draws its own check box images; without visual styles they come out flat. TMAC's list uses the
        ///     native classic ones, a sunken 13 x 13 box (DrawFrameControl DFCS_BUTTONCHECK).
        /// </summary>
        private void UseTmacListAppearance()
        {
            if (ConnectionsGrid is null || !ConnectionsGrid.IsHandleCreated)
            {
                return;
            }

            SendMessageW(ConnectionsGrid.Handle, 0x0030 /* WM_SETFONT */, _tmacListFont, new IntPtr(1));
            ConnectionsGrid.Invalidate();
        }

        private void UseClassicCheckBoxImages()
        {
            var images = ConnectionsGrid?.StateImageList;
            if (images is null || images.Images.Count < 2)
            {
                return;
            }

            for (var index = 0; index < 2; index++)
            {
                var bitmap = new Bitmap(images.ImageSize.Width, images.ImageSize.Height);
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Transparent);
                    var top = (images.ImageSize.Height - 13) / 2;
                    ControlPaint.DrawCheckBox(graphics, new Rectangle(1, top, 13, 13), index == 1 ? ButtonState.Checked : ButtonState.Normal);
                }

                images.Images[index] = bitmap;
            }
        }

        private void SetTrafficRows(string received, string receivedSpeed, string sent, string sentSpeed)
            => _trafficView?.SetValues(received, receivedSpeed, sent, sentSpeed);

        private void SyncPresetView()
        {
            if (_presetView is null)
            {
                return;
            }

            _syncingPresetView = true;
            try
            {
                _presetView.BeginUpdate();
                _presetView.Items.Clear();
                foreach (var item in _presetListBox!.Items)
                {
                    _presetView.Items.Add(new ListViewItem(item?.ToString() ?? string.Empty));
                }

                // TMAC opens with no preset highlighted although the first one's properties are shown.
                if (_presetViewShown)
                {
                    foreach (int index in _presetListBox.SelectedIndices)
                    {
                        _presetView.Items[index].Selected = true;
                    }
                }

                _presetView.EndUpdate();
            }
            finally
            {
                _syncingPresetView = false;
            }
        }

        private void MirrorPresetSelection()
        {
            if (_presetView is null || _syncingPresetView || !_presetViewShown)
            {
                return;
            }

            _syncingPresetView = true;
            try
            {
                var wanted = new HashSet<int>(_presetListBox!.SelectedIndices.Cast<int>());
                foreach (ListViewItem item in _presetView.Items)
                {
                    item.Selected = wanted.Contains(item.Index);
                }
            }
            finally
            {
                _syncingPresetView = false;
            }
        }

        private void PresetView_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_syncingPresetView)
            {
                return;
            }

            _presetViewShown = true;
            _syncingPresetView = true;
            try
            {
                _presetListBox!.BeginUpdate();
                _presetListBox.ClearSelected();
                foreach (int index in _presetView!.SelectedIndices)
                {
                    _presetListBox.SetSelected(index, true);
                }
                _presetListBox.EndUpdate();
            }
            finally
            {
                _syncingPresetView = false;
            }

            BindSelectedPresetDetails();
        }

        private void BuildTmacMenu()
        {
            // The text, order, separators and shortcuts of TMAC's Win32 menu (GetMenuString dump, December 6).
            MenuItem Item(string text, ToolStripMenuItem? source, Shortcut shortcut = Shortcut.None)
            {
                var item = new MenuItem(text) { Shortcut = shortcut, ShowShortcut = shortcut != Shortcut.None, Tag = source };
                if (source is not null)
                {
                    source.ShortcutKeys = Keys.None;
                    item.Click += (_, _) => source.PerformClick();
                }
                return item;
            }

            MenuItem Sub(string text, ToolStripMenuItem? source, params MenuItem[] items)
            {
                var menu = new MenuItem(text, items) { Tag = source };
                menu.Popup += (_, _) => SyncNativeMenu(menu);
                return menu;
            }

            MenuItem Sep() => new MenuItem("-");
            ToolStripMenuItem Find(ToolStripMenuItem parent, string text) => FindMenuItem(parent, text)
                ?? throw new InvalidOperationException("Menu item not found: " + text);

            _tmacMenu = new MainMenu(new[]
            {
                Sub("&File", FileMenu,
                    Item("Export Text &Report", ExportReportItem), Sep(),
                    Item("&Open Preset", OpenPresetItem, Shortcut.CtrlO), Item("&Save Preset", SavePresetItem, Shortcut.CtrlS),
                    Item("Save Preset &As", SavePresetAsItem), Sep(),
                    Item("&Import Preset", ImportPresetItem), Item("&Export Preset", ExportPresetItem), Sep(),
                    Item("Associate With &Preset Files (.tpf )", AssociateItem), Sep(),
                    Item("E&xit", ExitItem, Shortcut.CtrlQ)),
                Sub("&Action", ActionMenu,
                    Item("&Refresh", RefreshItem, Shortcut.F5), Sep(),
                    Item("Disable &Adapter", ToggleAdapterEnabledItem), Sep(),
                    Sub("DHCPv&4", Dhcp4Item,
                        Item("DHCPv4 &Enabled", DhcpEnabledItem), Sep(), Item("&Release IP", DhcpReleaseIpItem), Item("Re&new IP", DhcpRenewIpItem)),
                    Sub("DHCPv&6", _dhcpv6Menu,
                        Item("DHCPv6 &Enabled", _dhcpv6EnabledItem), Sep(), Item("&Release IP", _dhcpv6ReleaseItem), Item("Re&new IP", _dhcpv6RenewItem)),
                    Sep(), Item("Delete Network Adapter From Registry", DeleteItem)),
                Sub("&Options", OptionsMenu,
                    Item("Internet Explorer HTTP &Proxy", Find(OptionsMenu!, "Internet Explorer HTTP Proxy")), Sep(),
                    Item("Automatic &Updates Enabled", _automaticUpdatesItem), Item("System Tray &Icon", _showTrayIconItem),
                    Item("System Tray &Animation", _animateTrayIconItem), Item("Startup &File Association Check", _checkFileAssociationItem),
                    Item("Show Speed In &KBytes/sec", ShowSpeedInKBytesPerSecItem), Sep(),
                    Item("Show All A&dapters", ShowAllAdaptersItem), Item("Import &TMAC Settings...", _importTmacSettingsItem)),
                ManagementMenu(),
                Sub("&Help", HelpMenu,
                    Item("Help &Topics", HelpTopicsItem, Shortcut.F1), Item("&Command Line Parameters Help", CliParamsHelpItem), Sep(),
                    Item("Check For &Software Updates", CheckUpdateItem), Item("Update &Vendors List (OUI) From IEEE.org", UpdateOuiItem), Sep(),
                    Item("OpenMAC &Releases", Find(HelpMenu!, "OpenMAC Releases")), Item("OpenMAC &Website", Find(HelpMenu!, "OpenMAC Website")),
                    Item("Report An &Issue", Find(HelpMenu!, "Report An Issue")), Sep(),
                    Item("&About OpenMAC", AboutItem)),
            });
            AddStartupOption(_tmacMenu.MenuItems.Cast<MenuItem>().Single(item => ReferenceEquals(item.Tag, OptionsMenu)));
            Menu = _tmacMenu;
        }

        private static ToolStripMenuItem? FindMenuItem(ToolStripMenuItem parent, string text)
        {
            foreach (var entry in parent.DropDownItems.OfType<ToolStripMenuItem>())
            {
                if (string.Equals(entry.Text.Replace("&", string.Empty), text, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }

                if (FindMenuItem(entry, text) is { } nested)
                {
                    return nested;
                }
            }

            return null;
        }

        internal static void SyncNativeMenu(MenuItem menu)
        {
            foreach (MenuItem item in menu.MenuItems)
            {
                if (item.Tag is ToolStripMenuItem source)
                {
                    // The backing ToolStrip dropdown stays closed while the Win32 menu is open.
                    // Visible includes the parent window's state. Available records the item's own setting.
                    item.Enabled = source.Enabled && source.Available;
                    item.Checked = source.Checked;
                    if (source.Name == "ToggleAdapterEnabledItem")
                    {
                        item.Text = source.Text;
                    }
                }
            }
        }
    }
}
