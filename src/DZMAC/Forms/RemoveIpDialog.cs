using System;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's frmRemove with its runtime captions (A8:77738-77747, U16:2356-2385; form data at file offset 0x207E4; VM
    ///     geometry, December 7): a 382 x 107 client area, a white band with the centred question at (16,16,353,17) and the
    ///     checked "Permanently Remove ..." box at (88,43), then Remove (default) and Cancel.
    /// </summary>
    internal sealed class RemoveIpDialog : TmacDialogForm
    {
        private Rectangle? _owner;

        public RemoveIpDialog(IpSetting setting, bool ipv6) : base(Texts(setting, ipv6).Caption, 382, 107)
        {
            var (_, question, permanent) = Texts(setting, ipv6);
            var band = TmacDialog.WhiteBand(382, 65);
            var label = TmacDialog.Label(question, 16, 16, 353, 17, back: band.BackColor);
            label.TextAlign = ContentAlignment.TopCenter;
            Permanent = new CheckBox { Text = permanent, Checked = true, Bounds = new Rectangle(88, 43, 217, 13), BackColor = band.BackColor, TabIndex = 0 };
            band.Controls.AddRange(new Control[] { label, Permanent });
            var remove = TmacDialog.Button("Remove", 208, 75);
            remove.DialogResult = DialogResult.OK;
            remove.TabIndex = 1;
            var cancel = TmacDialog.Button("Cancel", 296, 75);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.TabIndex = 2;
            Controls.AddRange(new Control[] { band, remove, cancel });
            AcceptButton = remove;
            CancelButton = cancel;
            ActiveControl = Permanent;
        }

        public CheckBox Permanent { get; }

        protected override bool OwnedByApplicationWindow => false;

        /// <summary>Centres the dialog on a screen rectangle (TMAC's IP frame user control) instead of the screen.</summary>
        public RemoveIpDialog CenteredOn(Rectangle screen)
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

        internal static (string Caption, string Question, string Permanent) Texts(IpSetting setting, bool ipv6)
        {
            var family = ipv6 ? "IPv6" : "IPv4";
            return setting switch
            {
                IpSetting.Address => ($"Remove {family} Address?", $"Are you sure to remove the selected {family} addresses?", $"Permanently Remove {family} Address"),
                IpSetting.Gateway => ($"Remove {family} Default Gateway?", $"Are you sure you want to remove selected {family} default gateways?", $"Permanently Remove {family} Gateway"),
                _ => ($"Remove {family} DNS Server?", $"Are you sure you want to remove selected {family} DNS Servers?", $"Permanently Remove {family} DNS Server"),
            };
        }
    }
}
