using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal sealed class WifiRefusedDialog : Form
    {
        internal WifiRefusedDialog(WifiRetryPlan retry, string current)
        {
            SuspendLayout();
            Text = TmacMacChange.ChangeFailedTitle;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(468, 142);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;

            var message = new Label
            {
                Bounds = new Rectangle(16, 14, 436, 76),
                Text = $"The Wi-Fi adapter did not accept {retry.Requested.ToString(MacAddress.MacDelimiter.Dash)}.\r\n" +
                    $"It is using {current}.\r\n\r\nSome Wi-Fi adapters accept only private addresses."
            };
            var tryPrivate = TmacDialog.Button("&Try a private address (" + retry.Target.ToString(MacAddress.MacDelimiter.Dash) + ")", 16, 98, 336, 30);
            tryPrivate.DialogResult = DialogResult.Retry;
            var close = TmacDialog.Button("&Close", 362, 98, 90, 30);
            close.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { message, tryPrivate, close });
            AcceptButton = CancelButton = close;
            ActiveControl = close;
            DesktopTheme.Apply(this);
            ResumeLayout(true);
        }
    }
}
