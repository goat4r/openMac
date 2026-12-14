using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Presets;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's frmIEProxy (A8:77772-77783; form data at file offset 0x20DE0): caption "Internet Explorer HTTP Proxy
    ///     Settings", a white band with "Enable HTTP Proxy" and the right-aligned "HTTP Proxy Server" and "Port" labels,
    ///     server and port boxes that are enabled only with the check box, then OK (default) and Cancel. No confirmation box.
    /// </summary>
    internal sealed class WindowsProxyDialog : TmacDialogForm
    {
        public WindowsProxyDialog(WindowsProxySettings.Snapshot current, bool managed) : this(current, managed, null)
        {
        }

        public WindowsProxyDialog(WindowsProxySettings.Snapshot current, bool managed, TpfProxySettings? preset)
            : base("Internet Explorer HTTP Proxy Settings", 382, 139)
        {
            var (host, port) = Split(current.Server);
            var band = TmacDialog.WhiteBand(382, 97);
            band.TabIndex = 5;
            var enable = new CheckBox
            {
                Text = "Enable HTTP Proxy", Checked = current.Enabled, Bounds = new Rectangle(144, 16, 129, 13),
                BackColor = band.BackColor, Enabled = !managed, TabIndex = 0,
            };
            var server = new TextBox
            {
                Text = host, AutoSize = false, BackColor = band.BackColor, Bounds = new Rectangle(144, 39, 201, 19),
                AccessibleName = "HTTP Proxy Server", TabIndex = 1,
            };
            var portBox = new TextBox
            {
                Text = port.Length == 0 && host.Length == 0 ? "8080" : port, AutoSize = false, BackColor = band.BackColor,
                Bounds = new Rectangle(144, 64, 49, 19),
                AccessibleName = "HTTP Proxy Port", TabIndex = 2,
            };
            band.Controls.AddRange(new Control[]
            {
                enable, server, portBox,
                TmacDialog.Label("HTTP Proxy Server", 8, 41, 123, 13, right: true, back: band.BackColor),
                TmacDialog.Label("Port", 8, 67, 123, 13, right: true, back: band.BackColor),
            });
            var save = TmacDialog.Button("OK", 208, 107);
            save.Enabled = !managed;
            save.TabIndex = 3;
            var cancel = TmacDialog.Button("Cancel", 296, 107);
            cancel.TabIndex = 4;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { band, save, cancel });
            CancelButton = cancel;
            AcceptButton = save;
            ActiveControl = managed ? cancel : enable;

            void SyncEnabled() => server.Enabled = portBox.Enabled = enable.Enabled && enable.Checked;
            enable.CheckedChanged += (_, _) => SyncEnabled();
            SyncEnabled();

            save.Click += (_, _) =>
            {
                try
                {
                    var endpoint = portBox.Text.Trim().Length == 0 ? server.Text.Trim() : $"{server.Text.Trim()}:{portBox.Text.Trim()}";
                    _ = WindowsProxySettings.Save(current, enable.Checked, endpoint);
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex)
                {
                    AppError.Show(ex, this);
                }
            };
        }

        private static (string Host, string Port) Split(string endpoint)
        {
            var value = endpoint ?? string.Empty;
            var colon = value.LastIndexOf(':');
            return colon > 0 && value.IndexOf(':') == colon ? (value.Substring(0, colon), value.Substring(colon + 1)) : (value, string.Empty);
        }
    }
}
