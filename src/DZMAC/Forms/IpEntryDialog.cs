using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using Dzmac.Controls;
using Dzmac.Core;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's frmAddIPv4 / frmAddGWv4 / frmAddDNSv4 / frmAddIPv6 / frmAddGWv6 / frmAddDNSv6 (captions A8:77722-77860;
    ///     form data at file offsets 0x20298-0x21D80; VM geometry, December 7). Each has a white band with right-aligned
    ///     labels and the fields, then the default Add button and Cancel (81 x 25). IPv4 fields are TMAC's four-box address
    ///     control. The window is centred on the IP frame it was opened from (VB6 CenterOwner on the user control).
    /// </summary>
    internal sealed class IpEntryDialog : TmacDialogForm
    {
        private Rectangle? _owner;

        protected override bool OwnedByApplicationWindow => false;

        public IPAddress Address { get; private set; } = IPAddress.IPv6None;
        public int Value { get; private set; }
        public string? SubnetMask { get; private set; }

        public IpEntryDialog(IpSetting setting, bool ipv6, string initialText) : this(setting, ipv6, initialText, preset: false)
        {
        }

        internal static IpEntryDialog ForPreset(IpSetting setting, bool ipv6, string initialText)
            => new IpEntryDialog(setting, ipv6, initialText, preset: true);

        private IpEntryDialog(IpSetting setting, bool ipv6, string initialText, bool preset)
            : base(Caption(setting, ipv6), ipv6 ? 422 : 382, setting == IpSetting.DnsServer ? 107 : 139)
        {
            var allowScope = !preset || setting == IpSetting.DnsServer;
            var dns = setting == IpSetting.DnsServer;
            var band = TmacDialog.WhiteBand(ClientSize.Width, dns ? 65 : 97);
            band.TabIndex = 0;
            var buttonTop = dns ? 75 : 107;
            var add = TmacDialog.Button(setting switch { IpSetting.Address => "Add IP", IpSetting.Gateway => "Add Gateway", _ => "Add DNS" },
                ipv6 ? 248 : 208, buttonTop);
            var cancel = TmacDialog.Button("Cancel", ipv6 ? 336 : 296, buttonTop);
            add.TabIndex = 1;
            cancel.TabIndex = 2;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { band, add, cancel });
            AcceptButton = add;
            CancelButton = cancel;

            void Label(string text, int x, int y, int width) => band.Controls.Add(
                TmacDialog.Label(text, x, y, width, 13, right: true, back: band.BackColor));

            TextBox Box(string text, int x, int y, int width, bool center = false)
            {
                var box = new TextBox
                {
                    Text = text, AutoSize = false, Bounds = new Rectangle(x, y, width, 19),
                    TextAlign = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                };
                band.Controls.Add(box);
                return box;
            }

            // From the preset editor TMAC shows every Persistent box ticked and disabled (VM, December 7).
            CheckBox Persistent(string text, int x, int y, int width, bool enabled) => AddCheck(band,
                new CheckBox { Text = text, Checked = enabled || preset, Enabled = enabled && !preset, Bounds = new Rectangle(x, y, width, 13), BackColor = band.BackColor });

            Control addressField;
            Func<string> readAddress;
            TmacIpAddressBox? mask = null;
            TextBox? prefix = null;
            TextBox? metric = null;
            if (!ipv6)
            {
                var left = setting == IpSetting.Address ? 144 : 160;
                var top = dns ? 24 : 16;
                var address = new TmacIpAddressBox { Location = new Point(left, top), AccessibleName = "IPv4 address" };
                address.Text = initialText;
                band.Controls.Add(address);
                addressField = address;
                readAddress = () => address.Text;
                Shown += (_, _) => address.FocusFirstEmpty();
                switch (setting)
                {
                    case IpSetting.Address:
                        Label("IPv4 Address", 48, 21, 83);
                        Label("Subnet Mask", 48, 47, 83);
                        var slash = TmacDialog.Label("/", 280, 16, 6, 20, back: band.BackColor);
                        slash.Tag = TmacDialog.OwnFont;
                        slash.HandleCreated += (_, _) => SetRasterFont(slash, -16, 700);
                        band.Controls.Add(slash);
                        prefix = new TextBox { AutoSize = false, Bounds = new Rectangle(288, 16, 25, 22), TextAlign = HorizontalAlignment.Center, MaxLength = 2, AccessibleName = "Prefix" };
                        band.Controls.Add(prefix);
                        mask = new TmacIpAddressBox { Location = new Point(144, 43), AccessibleName = "Subnet mask" };
                        band.Controls.Add(mask);
                        Persistent("Persistent IP Address", 144, 75, 129, enabled: false);
                        break;
                    case IpSetting.Gateway:
                        Label("IPv4 Gateway Address", 24, 19, 124);
                        Label("Route Metric", 24, 44, 124);
                        metric = Box("0", 160, 43, 49);
                        metric.AccessibleName = "Route Metric";
                        Persistent("Persistent Default Gateway", 160, 72, 161, enabled: true);
                        break;
                    default:
                        Label("IPv4 DNS Server", 24, 27, 124);
                        break;
                }
            }
            else
            {
                var (left, top) = setting switch { IpSetting.Gateway => (136, 16), IpSetting.DnsServer => (128, 24), _ => (128, 16) };
                var address = Box(initialText, left, top, 257);
                address.MaxLength = 64;
                address.AccessibleName = "IPv6 address";
                addressField = address;
                readAddress = () => address.Text.Trim();
                Shown += (_, _) =>
                {
                    address.Focus();
                    address.SelectionStart = address.TextLength;
                };
                switch (setting)
                {
                    case IpSetting.Address:
                        Label("IPv6 Address", 32, 18, 83);
                        Label("Prefix", 32, 42, 83);
                        prefix = Box("64", 128, 40, 33, center: true);
                        prefix.MaxLength = 3;
                        prefix.AccessibleName = "Prefix";
                        Persistent("Persistent IP Address", 128, 69, 129, enabled: true);
                        break;
                    case IpSetting.Gateway:
                        Label("IPv6 Gateway Address", 8, 19, 116);
                        Label("Route Metric", 8, 44, 116);
                        metric = Box("0", 136, 43, 49);
                        metric.AccessibleName = "Route Metric";
                        Persistent("Persistent Default Gateway", 136, 72, 161, enabled: true);
                        break;
                    default:
                        Label("IPv6 DNS Server", 32, 26, 84);
                        break;
                }
            }

            add.Click += (_, _) =>
            {
                var value = readAddress();
                if (!IPAddress.TryParse(value, out var parsed)
                    || parsed.AddressFamily != (ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork)
                    || (!ipv6 && !IpAddressValidator.TryValidateIpv4Address(value, out _))
                    || (ipv6 && !allowScope && value.Contains("%")))
                {
                    // TMAC uses masked IPv4 controls; IPv6 text raises IPv6Address's format error.
                    if (ipv6)
                    {
                        AppError.Show(new AppException("The IPv6 address is not in a valid format."), this);
                    }

                    addressField.Focus();
                    return;
                }

                if (!ipv6 && setting == IpSetting.Address)
                {
                    var maskText = mask!.Text;
                    if (maskText.Length == 0 && int.TryParse(prefix!.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var bits)
                        && bits >= 0 && bits <= 32)
                    {
                        var raw = bits == 0 ? 0u : uint.MaxValue << (32 - bits);
                        maskText = string.Join(".", Enumerable.Reverse(BitConverter.GetBytes(raw)).Select(b => b.ToString(CultureInfo.InvariantCulture)));
                    }

                    if (!IpAddressValidator.TryValidateIpv4SubnetMask(maskText, out var normalized))
                    {
                        mask.FocusFirstEmpty();
                        return;
                    }

                    SubnetMask = normalized;
                    Value = IPAddress.Parse(normalized).GetAddressBytes().Sum(octet => Convert.ToString(octet, 2).Count(bit => bit == '1'));
                }
                else if (metric is not null)
                {
                    if (!ushort.TryParse(metric.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var routeMetric))
                    {
                        metric.Focus();
                        return;
                    }

                    Value = routeMetric;
                }
                else if (prefix is not null)
                {
                    if (!int.TryParse(prefix.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > 128)
                    {
                        prefix.Focus();
                        return;
                    }

                    Value = length;
                }

                Address = parsed;
                DialogResult = DialogResult.OK;
            };
        }

        /// <summary>Centres the dialog on a screen rectangle (TMAC's IP frame user control) instead of the screen.</summary>
        public IpEntryDialog CenteredOn(Rectangle screen)
        {
            _owner = screen;
            return this;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_owner is { } owner)
            {
                Location = TmacDialog.CenterOn(owner, Size);
            }
        }

        private static string Caption(IpSetting setting, bool ipv6)
        {
            var family = ipv6 ? "IPv6" : "IPv4";
            return setting switch
            {
                IpSetting.Address => $"Add {family} Address",
                IpSetting.Gateway => $"Add {family} Default Gateway",
                _ => $"Add {family} DNS Server",
            };
        }

        private static CheckBox AddCheck(Control parent, CheckBox box)
        {
            parent.Controls.Add(box);
            return box;
        }

        private static void SetRasterFont(Control control, int height, int weight)
        {
            var font = CreateFontW(height, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 0, 0, "MS Sans Serif");
            if (font != IntPtr.Zero)
            {
                SendMessageW(control.Handle, 0x0030, font, new IntPtr(1));
                control.Disposed += (_, _) => DeleteObject(font);
            }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight,
            uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint family, string name);

        [System.Runtime.InteropServices.DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern bool DeleteObject(IntPtr handle);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
