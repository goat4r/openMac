using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Controls;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's frmCreatePreset (form data at file offset 0x240A4; geometry from the VM, December 7), in dialog client
    ///     coordinates:
    ///     <list type="bullet">
    ///         <item>a 607 x 395 client area; an SSTab at (8,8,593,349); Save (432,364) and Cancel (520,364), 81 x 25;</item>
    ///         <item>MAC page: frames "Preset Name" (16,36,577,49), "MAC Address" (16,92,577,121) and "Internet Explorer HTTP
    ///             Proxy" (16,220,577,129), with right-aligned 73 x 17 labels at x 184;</item>
    ///         <item>IP pages: a "Parameters" frame (16,36,577,313), check boxes at x 32 and 56, and a right-hand frame with
    ///             three lists (IPv4 at x 360, 225 wide; IPv6 at x 236, 349 wide).</item>
    ///     </list>
    /// </summary>
    internal sealed partial class PresetEditorDialog
    {
        private MacTextBox? _tmacMacBox;
        private TmacTabPainter? _tmacTabs;
        private readonly System.Collections.Generic.List<TmacListPainter> _tmacListPainters = new();

        protected override CreateParams CreateParams => TmacDialog.OwnedByApplication(base.CreateParams);

        protected override void SetVisibleCore(bool value)
        {
            if (value)
            {
                TmacDialog.OwnByApplication(this);
            }

            base.SetVisibleCore(value);
        }

        private void ApplyTmacLayout()
        {
            SuspendLayout();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowIcon = false;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(607, 395);
            BackColor = SystemColors.Control;
            ForeColor = SystemColors.ControlText;

            var tabs = EditorTabControl!;
            Reparent(tabs, this, new Rectangle(8, 8, 593, 349));
            Reparent(SaveButton!, this, new Rectangle(432, 364, 81, 25));
            Reparent(CancelDialogButton!, this, new Rectangle(520, 364, 81, 25));
            MainLayoutPanel!.Visible = false;
            tabs.DrawMode = TabDrawMode.Normal;
            tabs.DrawItem -= PaintEditorTab;
            _tmacTabs = new TmacTabPainter(tabs, TmacDialog.RasterFont, TmacTabPainter.PresetTabs);
            AcceptButton = SaveButton;
            CancelButton = CancelDialogButton;
            ActiveControl = tabs;

            // TMAC's custom MAC field is the six-box control of the main window.
            _tmacMacBox = new MacTextBox { AccessibleName = "Custom MAC address" };
            _tmacMacBox.UseTmacLayout();
            _tmacMacBox.Text = FormatMac(_customMacTextBox!.Text);
            _tmacMacBox.Enabled = _customMacTextBox.Enabled;
            _tmacMacBox.TextChanged += (_, _) => _customMacTextBox.Text = _tmacMacBox.Text.Replace("-", string.Empty);
            _customMacTextBox.EnabledChanged += (_, _) => _tmacMacBox.Enabled = _customMacTextBox.Enabled;
            _customMacTextBox.Visible = false;
            ResumeLayout(false);

            Load += (_, _) =>
            {
                PlaceTmacControls();
                TmacDialog.Style(this);
                DesktopTheme.Apply(this);
                TmacDialog.CenterOnScreen(this);
            };
            HandleCreated += (_, _) => TmacDialog.ShowCues(this);
        }

        private void PlaceTmacControls()
        {
            var tabs = EditorTabControl!;
            var display = tabs.DisplayRectangle;
            var page = new Point(tabs.Left + display.Left, tabs.Top + display.Top);

            void Place(Control control, Control parent, int x, int y, int width, int height)
            {
                Reparent(control, parent, new Rectangle(x - page.X, y - page.Y, width, height));
            }

            // MAC Address & HTTP Proxy.
            var mac = MacTabPage!;
            Place(PresetNameGroupBox!, mac, 16, 36, 577, 49);
            Place(PresetNameLabel!, mac, 184, 53, 73, 17);
            PresetNameLabel!.Text = "Preset Name:";
            PresetNameLabel.TextAlign = ContentAlignment.TopRight;
            Place(_presetNameTextBox!, mac, 264, 52, 169, 19);
            Place(MacGroupBox!, mac, 16, 92, 577, 121);
            Place(_includeMacCheckBox!, mac, 32, 116, 137, 13);
            Place(_useRandomMacRadio!, mac, 176, 116, 153, 13);
            Place(_useRandom02MacRadio!, mac, 176, 137, 233, 13);
            Place(_useOriginalMacRadio!, mac, 176, 159, 153, 13);
            Place(_useCustomMacRadio!, mac, 176, 181, 81, 13);
            Place(_tmacMacBox!, mac, 264, 179, 184, 20);
            _tmacMacBox!.BorderStyle = BorderStyle.Fixed3D;
            Place(ProxyGroupBox!, mac, 16, 220, 577, 129);
            var proxy = _networkFields.TmacProxy;
            Place(proxy.Include, mac, 32, 244, 209, 13);
            Place(proxy.Enable, mac, 264, 268, 153, 17);
            Place(proxy.ServerLabel, mac, 184, 293, 73, 17);
            Place(proxy.Server, mac, 264, 292, 169, 19);
            Place(proxy.PortLabel, mac, 184, 317, 73, 17);
            Place(proxy.Port, mac, 264, 316, 57, 19);
            foreach (var label in new[] { proxy.ServerLabel, proxy.PortLabel })
            {
                label.TextAlign = ContentAlignment.TopRight;
            }

            foreach (var group in new[] { PresetNameGroupBox!, MacGroupBox!, ProxyGroupBox! })
            {
                group.SendToBack();
            }

            MacLayoutPanel!.Visible = false;

            // Internet Protocol v4 and v6.
            foreach (var ip in _networkFields.TmacPages)
            {
                var target = ip.Page;
                target.Padding = Padding.Empty;
                Place(ip.Parameters, target, 16, 36, 577, 313);
                ip.Parameters.Dock = DockStyle.None;
                var optionWidth = ip.Ipv6 ? 129 : 137;
                for (var i = 0; i < ip.Options.Length; i++)
                {
                    Place(ip.Options[i], target, i == 0 ? 32 : 56, 60 + 24 * i, i == 0 ? 161 : optionWidth, 13);
                    ip.Options[i].AutoSize = false;
                }

                var (left, width) = ip.Ipv6 ? (236, 349) : (360, 225);
                Place(ip.Group, target, left, 52, width, 292);
                ip.Group.Dock = DockStyle.None;
                var tops = new[] { (68, 105), (180, 73), (260, 73) };
                // The main window's column widths; raised (clickable) headers.
                var widths = ip.Ipv6 ? new[] { new[] { 267, 43 }, new[] { 263, 47 }, new[] { 310 } }
                    : new[] { new[] { 93, 93 }, new[] { 140, 47 }, new[] { 187 } };
                for (var i = 0; i < ip.Lists.Length; i++)
                {
                    var list = ip.Lists[i];
                    list.Dock = DockStyle.None;
                    list.Tag = MainForm.TmacFixedColumns;
                    list.Margin = Padding.Empty;
                    list.HeaderStyle = ColumnHeaderStyle.Clickable;
                    for (var c = 0; c < widths[i].Length && c < list.Columns.Count; c++)
                    {
                        list.Columns[c].Width = widths[i][c];
                    }

                    Place(list, target, left + 8, tops[i].Item1, width - 16, tops[i].Item2);
                    _tmacListPainters.Add(new TmacListPainter(list, TmacDialog.RasterFont, -1));
                    TmacDialog.SetCenterOwner(list, ip.Group);
                }

                ip.Layout.Visible = false;
                ip.Group.SendToBack();
                ip.Parameters.SendToBack();
            }
        }

        private static void Reparent(Control control, Control parent, Rectangle bounds)
        {
            control.Dock = DockStyle.None;
            control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            control.Margin = Padding.Empty;
            if (control.Parent != parent)
            {
                control.Parent?.Controls.Remove(control);
                parent.Controls.Add(control);
            }

            if (control is CheckBox or RadioButton or Label or TextBox)
            {
                control.AutoSize = false;
            }

            control.Bounds = bounds;
            control.BringToFront();
        }

        private static string FormatMac(string? value)
        {
            var hex = (value ?? string.Empty).Replace("-", string.Empty).Replace(":", string.Empty).Trim();
            if (hex.Length != 12)
            {
                return string.Empty;
            }

            return string.Join("-", hex.Substring(0, 2), hex.Substring(2, 2), hex.Substring(4, 2), hex.Substring(6, 2),
                hex.Substring(8, 2), hex.Substring(10, 2));
        }
    }
}
