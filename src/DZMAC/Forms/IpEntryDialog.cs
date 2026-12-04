using System;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal sealed class IpEntryDialog : Form
    {
        public IPAddress Address { get; private set; } = IPAddress.IPv6None;
        public int Value { get; private set; }
        public string? SubnetMask { get; private set; }

        public IpEntryDialog(IpSetting setting, bool ipv6, string initialText) : this(setting, ipv6, initialText, preset: false)
        {
        }

        internal static IpEntryDialog ForPreset(IpSetting setting, bool ipv6, string initialText)
            => new IpEntryDialog(setting, ipv6, initialText, preset: true);

        private IpEntryDialog(IpSetting setting, bool ipv6, string initialText, bool preset)
        {
            var allowScope = !preset || setting == IpSetting.DnsServer;
            var compactPreset = preset && ipv6 && setting != IpSetting.Address;
            var family = ipv6 ? "IPv6" : "IPv4";
            var noun = setting switch
            {
                IpSetting.Address => "Address",
                IpSetting.Gateway => "Gateway",
                _ => "DNS Server",
            };
            Text = $"Add {family} {noun}";
            Icon = AppIconProvider.GetIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(386, setting == IpSetting.DnsServer ? 112 : 142);

            var address = new TextBox { AccessibleName = $"{family} address", Text = initialText, Dock = DockStyle.Fill, MaxLength = 64 };
            var useMask = !ipv6 && setting == IpSetting.Address;
            var mask = useMask ? new TextBox { AccessibleName = "Subnet mask", Text = "255.255.255.0", Width = 120 } : null;
            var routeMetric = compactPreset && setting == IpSetting.Gateway
                ? new TextBox { AccessibleName = "Route Metric", Text = "0", MaxLength = 5, TabIndex = 1 }
                : null;
            var number = setting != IpSetting.DnsServer && !useMask && routeMetric is null
                ? new NumericUpDown
                {
                    AccessibleName = setting == IpSetting.Address ? "Prefix length" : "Metric",
                    Maximum = setting == IpSetting.Address ? 128 : ushort.MaxValue,
                    Value = setting == IpSetting.Address ? 64 : 0,
                    Width = 78,
                }
                : null;
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var add = new Button { Text = "Add", AutoSize = true };
            if (compactPreset)
                LayoutPresetIpv6Entry(address, routeMetric, add, cancel);
            else
                LayoutEntry(family, address, mask, number, add, cancel);
            AcceptButton = add;
            CancelButton = cancel;

            Shown += (_, _) =>
            {
                address.Focus();
                address.SelectionStart = address.TextLength;
            };
            add.Click += (_, _) =>
            {
                var value = address.Text.Trim();
                if (!IPAddress.TryParse(value, out var parsed)
                    || parsed.AddressFamily != (ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork)
                    || (!ipv6 && !IpAddressValidator.TryValidateIpv4Address(value, out _))
                    || (ipv6 && !allowScope && value.Contains("%")))
                {
                    MessageBox.Show(this, $"Enter an {family} address.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    address.Focus();
                    return;
                }

                if (mask is not null)
                {
                    if (!IpAddressValidator.TryValidateIpv4SubnetMask(mask.Text.Trim(), out var normalized))
                    {
                        MessageBox.Show(this, "Enter a valid subnet mask.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        mask.Focus();
                        return;
                    }
                    SubnetMask = normalized;
                    Value = IPAddress.Parse(normalized).GetAddressBytes()
                        .Sum(octet => Convert.ToString(octet, 2).Count(bit => bit == '1'));
                }
                else if (routeMetric is not null)
                {
                    if (!ushort.TryParse(routeMetric.Text.Trim(), System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out var metric))
                    {
                        MessageBox.Show(this, "Enter a route metric from 0 to 65535.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        routeMetric.Focus();
                        return;
                    }
                    Value = metric;
                }
                else
                {
                    Value = number is null ? 0 : (int)number.Value;
                }
                Address = parsed;
                DialogResult = DialogResult.OK;
            };

        }

        private void LayoutPresetIpv6Entry(TextBox address, TextBox? routeMetric, Button add, Button cancel)
        {
            var gateway = routeMetric is not null;
            var highContrast = SystemInformation.HighContrast;
            Text = gateway ? "Add IPv6 Default Gateway" : "Add IPv6 DNS Server";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ShowIcon = false;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(422, gateway ? 139 : 107);
            if (!highContrast)
            {
                BackColor = Color.FromArgb(240, 240, 240);
                ForeColor = Color.Black;
                add.BackColor = cancel.BackColor = BackColor;
                add.ForeColor = cancel.ForeColor = ForeColor;
                address.BackColor = Color.White;
                address.ForeColor = Color.Black;
            }
            var fields = new Panel
            {
                Bounds = new Rectangle(0, 0, ClientSize.Width, gateway ? 97 : 65),
                BackColor = highContrast ? SystemColors.Window : Color.White,
                ForeColor = highContrast ? SystemColors.WindowText : Color.Black,
                TabIndex = 0
            };
            var addressCaption = gateway ? "IPv6 Gateway Address" : "IPv6 DNS Server";
            address.AccessibleName = gateway ? "IPv6 gateway address" : "IPv6 DNS server address";
            address.Dock = DockStyle.None;
            address.AutoSize = false;
            address.TabIndex = 0;
            address.Bounds = gateway ? new Rectangle(136, 16, 257, 19) : new Rectangle(128, 24, 257, 19);
            fields.Controls.Add(address);
            AddCaption(addressCaption, gateway ? new Rectangle(8, 19, 116, 13) : new Rectangle(32, 26, 84, 13));
            if (routeMetric is not null)
            {
                routeMetric.AutoSize = false;
                routeMetric.Bounds = new Rectangle(136, 43, 49, 19);
                routeMetric.BackColor = address.BackColor;
                routeMetric.ForeColor = address.ForeColor;
                fields.Controls.Add(routeMetric);
                AddCaption("Route Metric", new Rectangle(8, 44, 116, 13));
                fields.Controls.Add(new CheckBox
                {
                    Text = "Persistent Default Gateway", Checked = true, Enabled = false, TabStop = false, FlatStyle = FlatStyle.System,
                    Bounds = new Rectangle(136, 72, 161, 13)
                });
            }

            add.Text = gateway ? "Add Gateway" : "Add DNS";
            add.AutoSize = cancel.AutoSize = false;
            add.TabIndex = 1;
            cancel.TabIndex = 2;
            add.Bounds = new Rectangle(248, fields.Bottom + 10, 81, 25);
            cancel.Bounds = new Rectangle(336, fields.Bottom + 10, 81, 25);
            Controls.AddRange(new Control[] { fields, add, cancel });
            if (!highContrast)
            {
                foreach (Control control in fields.Controls)
                {
                    MainForm.ApplyReferenceFont(control);
                    if (control is TextBox || control is CheckBox)
                        MainForm.UseClassicWindowTheme(control);
                }

                // An unthemed Windows push button always draws its caption in COLOR_BTNTEXT.
                // On a dark system palette that color is too light for this form's light button face.
                if (SystemColors.ControlText.GetBrightness() <= 0.5f)
                {
                    foreach (var button in new[] { add, cancel })
                    {
                        button.FlatStyle = FlatStyle.System;
                        MainForm.ApplyReferenceFont(button);
                        MainForm.UseClassicWindowTheme(button);
                    }
                }
                else
                {
                    add.FlatStyle = cancel.FlatStyle = FlatStyle.Flat;
                    add.FlatAppearance.BorderColor = cancel.FlatAppearance.BorderColor = Color.FromArgb(96, 96, 96);
                    var buttonFont = new Font(FontFamily.GenericSansSerif, 6.5f);
                    add.Font = cancel.Font = buttonFont;
                    Disposed += (_, _) => buttonFont.Dispose();
                }
            }

            void AddCaption(string text, Rectangle bounds) => fields.Controls.Add(new Label
            {
                Text = text, Bounds = bounds, TextAlign = ContentAlignment.MiddleRight,
                FlatStyle = FlatStyle.System, TabStop = false
            });
        }

        private void LayoutEntry(string family, TextBox address, TextBox? mask, NumericUpDown? number, Button add, Button cancel)
        {
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(add);

            var layout = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Padding = new Padding(12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow($"{family} address", address);
            if (mask is not null)
            {
                AddRow(mask.AccessibleName, mask);
            }
            if (number is not null)
            {
                AddRow(number.AccessibleName, number);
            }
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(buttons, 0, layout.RowCount++);
            layout.SetColumnSpan(buttons, 2);
            Controls.Add(layout);

            void AddRow(string label, Control input)
            {
                var row = layout.RowCount++;
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                layout.Controls.Add(input, 1, row);
            }
        }
    }
}
