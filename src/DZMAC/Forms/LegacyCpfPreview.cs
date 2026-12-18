using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    internal sealed class LegacyCpfPreview : Form
    {
        private readonly LegacyCpfFile _file;
        private readonly ListBox _presets = new ListBox
        {
            AccessibleName = "Legacy presets",
            Dock = DockStyle.Fill,
            HorizontalScrollbar = true,
            IntegralHeight = false
        };
        private readonly ListView _details = new ListView
        {
            AccessibleName = "Stored preset fields",
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            UseCompatibleStateImageBehavior = false
        };

        public LegacyCpfPreview(string path, LegacyCpfFile file)
        {
            _file = file;
            Text = $"Legacy presets — {Path.GetFileName(path)}";
            Icon = AppIconProvider.GetIcon();
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(760, 400);
            MinimumSize = new Size(590, 320);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var summary = new Label
            {
                AutoSize = true,
                Text = $"Format version {file.Version}   ·   {file.Presets.Count} {(file.Presets.Count == 1 ? "preset" : "presets")}",
                Margin = new Padding(3, 0, 3, 8)
            };
            layout.Controls.Add(summary, 0, 0);
            layout.SetColumnSpan(summary, 2);
            layout.Controls.Add(_presets, 0, 1);
            layout.Controls.Add(_details, 1, 1);

            var close = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(3, 8, 3, 0)
            };
            layout.Controls.Add(close, 1, 2);
            CancelButton = close;
            Load += (_, _) => DesktopTheme.Apply(this);

            _details.Columns.Add("Field", 115);
            _details.Columns.Add("Stored value", 260);
            _details.SizeChanged += (_, _) =>
                _details.Columns[1].Width = System.Math.Max(160, _details.ClientSize.Width - _details.Columns[0].Width - 4);

            _presets.SelectedIndexChanged += (_, _) => DisplayPreset();
            foreach (var preset in file.Presets)
            {
                _presets.Items.Add(string.IsNullOrWhiteSpace(preset.Name) ? "(Unnamed preset)" : preset.Name);
            }

            if (_presets.Items.Count > 0)
            {
                _presets.SelectedIndex = 0;
            }
        }

        private void DisplayPreset()
        {
            _details.BeginUpdate();
            try
            {
                _details.Items.Clear();
                if (_presets.SelectedIndex < 0)
                {
                    return;
                }

                var preset = _file.Presets[_presets.SelectedIndex];
                AddField("Flags", $"0x{preset.Flags:X2}");
                AddField("Custom MAC", preset.CustomAddress);
                AddField("IPv4 import", DescribeIpv4Import(preset));
                AddField("IPv4 addresses", string.Join(", ", preset.Addresses));
                AddField("Subnet masks", string.Join(", ", preset.SubnetMasks));
                AddField("Gateways", string.Join(", ", preset.Gateways));
                AddField("Gateway metrics", string.Join(", ", preset.Metrics));
                AddField("DNS servers", string.Join(", ", preset.DnsServers));

                if (_file.Version == 1)
                {
                    var proxyImport = !preset.ImportsProxy ? "Unchanged" : preset.ImportedProxyIsEnabled ? "Enabled" : "Disabled";
                    AddField("Proxy import", proxyImport);
                    AddField("Proxy server", preset.ProxyServer);
                    AddField("Proxy port", preset.ProxyPort?.ToString(CultureInfo.InvariantCulture));
                }
            }
            finally
            {
                _details.EndUpdate();
            }
        }

        private static string DescribeIpv4Import(LegacyCpfPreset preset)
        {
            if (preset.ImportsDhcp)
            {
                return "Use DHCP";
            }

            var fields = new List<string>(3);
            if (preset.ImportsAddresses)
            {
                fields.Add("addresses and masks");
            }
            if (preset.ImportsGateways)
            {
                fields.Add("gateways");
            }
            if (preset.ImportsDnsServers)
            {
                fields.Add("DNS servers");
            }

            return fields.Count == 0 ? "Unchanged" : string.Join(", ", fields);
        }

        private void AddField(string label, string? value) =>
            _details.Items.Add(new ListViewItem(new[] { label, string.IsNullOrEmpty(value) ? "—" : value }));
    }
}
