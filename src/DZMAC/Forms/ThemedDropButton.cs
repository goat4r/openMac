using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Even a flat combo uses Windows colours for its drop-down button and disabled text.
    internal sealed class ThemedDropButton : NativeWindow
    {
        private readonly ComboBox _combo;
        private Edit? _edit;

        internal ThemedDropButton(ComboBox combo)
        {
            _combo = combo;
            combo.HandleCreated += Attach;
            combo.HandleDestroyed += Release;
            if (combo.IsHandleCreated) Attach(combo, EventArgs.Empty);
        }

        private void Attach(object sender, EventArgs e)
        {
            AssignHandle(_combo.Handle);
            if (_combo.DropDownStyle == ComboBoxStyle.DropDownList) return;
            var edit = FindWindowExW(Handle, IntPtr.Zero, "Edit", null);
            if (edit != IntPtr.Zero) _edit = new Edit(_combo, edit);
        }

        private void Release(object sender, EventArgs e)
        {
            _edit?.ReleaseHandle();
            _edit = null;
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
            if (!IsPaint(m) || Handle == IntPtr.Zero) return;
            using var g = PaintGraphics(m);
            var client = _combo.ClientRectangle;
            if (!_combo.Enabled && _combo.DropDownStyle == ComboBoxStyle.DropDownList)
            {
                var field = Rectangle.Inflate(client, -1, -1);
                field.Width -= SystemInformation.HorizontalScrollBarArrowWidth;
                PaintText(g, _combo, field);
            }
            Paint(g, client, _combo.Enabled);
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

        private static bool IsPaint(Message m) => m.Msg is 0x000F or 0x0318 /* WM_PAINT, WM_PRINTCLIENT */ && DesktopTheme.IsStyled;

        private static Graphics PaintGraphics(Message m)
            => m.WParam == IntPtr.Zero ? Graphics.FromHwnd(m.HWnd) : Graphics.FromHdc(m.WParam);

        private static void PaintText(Graphics g, ComboBox combo, Rectangle area)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            using var field = new SolidBrush(DesktopTheme.Field);
            g.FillRectangle(field, area);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            if (combo.DropDownStyle != ComboBoxStyle.DropDownList) flags |= TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, combo.Text, combo.Font, area, DesktopTheme.Muted, flags);
        }

        // An editable combo draws the text in a separate child window, after the parent has painted.
        private sealed class Edit : NativeWindow
        {
            private readonly ComboBox _combo;

            internal Edit(ComboBox combo, IntPtr edit)
            {
                _combo = combo;
                AssignHandle(edit);
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (!IsPaint(m) || _combo.Enabled || !GetClientRect(Handle, out var area)) return;
                using var g = PaintGraphics(m);
                PaintText(g, _combo, area);
            }
        }

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string? name);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out Rectangle area);
    }
}