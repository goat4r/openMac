using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    /// <summary>
    ///     TMAC's traffic readout under the chart, painted as measured in the VM (December 7): a 229 x 59 box with a 1 px
    ///     (100,100,100) border, a (248,248,248) background, (240,240,240) grid lines every 14 px from y = 1 and at x = 54,
    ///     and four rows in MS Sans Serif — red for received, green for sent — with the labels at x = 5 and values at x = 60.
    /// </summary>
    internal sealed class TmacTrafficReadout : Control
    {
        private static readonly Color Received = Color.FromArgb(192, 0, 0);
        private static readonly Color Sent = Color.FromArgb(0, 128, 0);
        private readonly string[] _values = { "0 byte (0 bytes)", "0 B/s (0 bytes)", "0 byte (0 bytes)", "0 B/s (0 bytes)" };
        private static readonly string[] Labels = { "Received", "   --Speed", "Sent", "   --Speed" };

        public TmacTrafficReadout()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public IntPtr NativeFont { get; set; }

        public void SetValues(string received, string receivedSpeed, string sent, string sentSpeed)
        {
            var values = new[] { received, receivedSpeed, sent, sentSpeed };
            if (Array.Equals(values, _values))
            {
                return;
            }

            var changed = false;
            for (var i = 0; i < values.Length; i++)
            {
                changed |= _values[i] != values[i];
                _values[i] = values[i];
            }

            if (changed)
            {
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var contrast = SystemInformation.HighContrast;
            g.Clear(contrast ? SystemColors.Window : DesktopTheme.IsDark ? DesktopTheme.Field : Color.FromArgb(248, 248, 248));
            using (var grid = new Pen(contrast ? SystemColors.GrayText : DesktopTheme.Grid))
            {
                for (var y = 1; y < Height - 1; y += 14)
                {
                    g.DrawLine(grid, 1, y, Width - 2, y);
                }

                g.DrawLine(grid, 54, 1, 54, Height - 2);
            }

            using (var border = new Pen(contrast ? SystemColors.WindowText : Color.FromArgb(100, 100, 100)))
            {
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }

            var hdc = g.GetHdc();
            try
            {
                var old = SelectObject(hdc, NativeFont);
                SetBkMode(hdc, 1);
                var receive = contrast ? SystemColors.WindowText : DesktopTheme.IsDark ? Color.FromArgb(255, 137, 143) : Received;
                var send = contrast ? SystemColors.WindowText : DesktopTheme.IsDark ? Color.FromArgb(112, 214, 158) : Sent;
                for (var row = 0; row < 4; row++)
                {
                    SetTextColor(hdc, ColorTranslator.ToWin32(row < 2 ? receive : send));
                    var top = 2 + 14 * row;
                    var label = new RECT { left = 5, top = top, right = 54, bottom = top + 13 };
                    DrawTextW(hdc, Labels[row], -1, ref label, 0x20 | 0x800);
                    var value = new RECT { left = 60, top = top, right = Width - 2, bottom = top + 13 };
                    DrawTextW(hdc, _values[row], -1, ref value, 0x20 | 0x800);
                }

                SelectObject(hdc, old);
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int DrawTextW(IntPtr hdc, string text, int count, ref RECT rect, uint format);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int SetBkMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern int SetTextColor(IntPtr hdc, int color);
    }
}
