using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    internal sealed class WindowsProxyDialog : Form
    {
        public WindowsProxyDialog(WindowsProxySettings.Snapshot current, bool managed) : this(current, managed, null)
        {
        }

        public WindowsProxyDialog(WindowsProxySettings.Snapshot current, bool managed, TpfProxySettings? preset)
        {
            Text = preset is null ? "Internet Explorer HTTP Proxy Settings" : "Apply preset proxy";
            Icon = AppIconProvider.GetIcon();
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            AutoScaleMode = AutoScaleMode.Font;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(500, 205);

            var usePreset = !managed && preset is { Included: true };
            var enabled = usePreset ? preset!.Enabled : current.Enabled;
            var endpoint = usePreset && enabled
                ? WindowsProxySettings.FormatPresetEndpoint(preset!.Server, preset.Port)
                : current.Server;
            var enable = new CheckBox { Text = "Use a manual proxy for this Windows account", Checked = enabled, AutoSize = true };
            var server = new TextBox { Text = endpoint, Dock = DockStyle.Fill, AccessibleName = "Proxy address and port" };
            var save = new Button { Text = "Save", AutoSize = true };
            var cancel = new Button { Text = managed ? "Close" : "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            var status = new Label { AutoSize = true, MaximumSize = new Size(455, 0) };
            if (managed)
            {
                status.Text = "Windows policy manages these proxy settings.";
            }
            else
            {
                status.Text = $"Automatic detection {(current.UsesAutoDetection ? "on" : "off")}   ·   Setup script {(current.HasAutomaticScript ? "on" : "off")}";
            }

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(save);
            var layout = new TableLayoutPanel { Padding = new Padding(12), Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            for (var row = 0; row < 4; row++)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(enable, 0, 0);
            layout.Controls.Add(new Label { Text = "Proxy address and port", AutoSize = true, Margin = new Padding(3, 14, 3, 3) }, 0, 1);
            layout.Controls.Add(server, 0, 2);
            layout.Controls.Add(status, 0, 3);
            layout.Controls.Add(buttons, 0, 5);
            Controls.Add(layout);
            CancelButton = cancel;
            AcceptButton = save;

            enable.Enabled = !managed;
            save.Visible = !managed;
            server.ReadOnly = managed || !enable.Checked;
            enable.CheckedChanged += (_, _) => server.ReadOnly = !enable.Checked;
            save.Click += (_, _) =>
            {
                try
                {
                    if (!WindowsProxySettings.Save(current, enable.Checked, server.Text))
                    {
                        MessageBox.Show(this, "Windows saved the proxy settings. Restart any affected applications to pick up the change.",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }

                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.IO.InvalidDataException
                    || ex is System.ComponentModel.Win32Exception || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
        }
    }
}
