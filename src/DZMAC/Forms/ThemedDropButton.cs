using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // A flat combo box still fills its drop-down button with Windows' own button colour. Paint over the button only.
    internal sealed class ThemedDropButton : NativeWindow
    {
        private readonly ComboBox _combo;

        internal ThemedDropButton(ComboBox combo)
        {
            _combo = combo;
            combo.HandleCreated += Attach;
            combo.HandleDestroyed += Release;
            if (combo.IsHandleCreated) Attach(combo, EventArgs.Empty);
        }

        private void Attach(object sender, EventArgs e) => AssignHandle(_combo.Handle);

        private void Release(object sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
        }

        internal void Detach()
        {
            _combo.HandleCreated -= Attach;
            _combo.HandleDestroyed -= Release;
            Release(_combo, EventArgs.Empty);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000F /* WM_PAINT */ || !DesktopTheme.IsStyled || Handle == IntPtr.Zero) return;
            using var g = Graphics.FromHwnd(Handle);
            Paint(g, _combo.ClientRectangle, _combo.Enabled);
        }

        internal static void Paint(Graphics g, Rectangle client, bool enabled)
        {
            var width = SystemInformation.HorizontalScrollBarArrowWidth;
            var button = new Rectangle(client.Right - width - 1, client.Top + 1, width, client.Height - 2);
            if (button.Width < 5 || button.Height < 5) return;
            using (var face = new SolidBrush(DesktopTheme.Raised)) g.FillRectangle(face, button);
            using (var edge = new Pen(DesktopTheme.Edge)) g.DrawLine(edge, button.Left, button.Top, button.Left, button.Bottom - 1);
            var x = button.Left + button.Width / 2;
            var y = button.Top + button.Height / 2 - 1;
            g.SmoothingMode = SmoothingMode.None;
            using var arrow = new SolidBrush(enabled ? DesktopTheme.Text : DesktopTheme.Muted);
            for (var row = 0; row < 4; row++) g.FillRectangle(arrow, x - 3 + row, y + row, 7 - row * 2, 1);
        }
    }
}