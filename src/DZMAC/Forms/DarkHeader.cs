using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Native list headers ignore ListView.ForeColor. Paint only the header, keeping native sizing and sorting.
    internal sealed class DarkHeader : NativeWindow
    {
        private readonly ListView _list;

        internal DarkHeader(ListView list)
        {
            _list = list;
            list.HandleCreated += Attach;
            list.HandleDestroyed += Release;
            if (list.IsHandleCreated) Attach(list, EventArgs.Empty);
        }

        private void Attach(object sender, EventArgs e)
        {
            var header = SendMessage(_list.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero) AssignHandle(header);
        }

        private void Release(object sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
        }

        internal void Detach()
        {
            _list.HandleCreated -= Attach;
            _list.HandleDestroyed -= Release;
            Release(_list, EventArgs.Empty);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0014 /* WM_ERASEBKGND */)
            {
                m.Result = (IntPtr)1;
                return;
            }
            if (m.Msg != 0x000F /* WM_PAINT */)
            {
                base.WndProc(ref m);
                return;
            }

            var hdc = BeginPaint(m.HWnd, out var paint);
            try
            {
                using var g = Graphics.FromHdc(hdc);
                using var face = new SolidBrush(DesktopTheme.Raised);
                using var divider = new Pen(DesktopTheme.Edge);
                g.FillRectangle(face, g.VisibleClipBounds);
                for (var i = 0; i < _list.Columns.Count; i++)
                {
                    var bounds = new Rect();
                    if (SendMessage(Handle, 0x1207 /* HDM_GETITEMRECT */, (IntPtr)i, ref bounds) == IntPtr.Zero) continue;
                    var column = _list.Columns[i];
                    var align = column.TextAlign switch
                    {
                        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                        HorizontalAlignment.Right => TextFormatFlags.Right,
                        _ => TextFormatFlags.Left
                    };
                    var area = Rectangle.FromLTRB(bounds.Left + 2, bounds.Top, bounds.Right - 2, bounds.Bottom);
                    if (area.Width <= 0) continue;
                    TextRenderer.DrawText(g, column.Text, _list.Font, area, DesktopTheme.Text,
                        align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                    g.DrawLine(divider, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);
                }
            }
            finally { EndPaint(m.HWnd, ref paint); }
            m.Result = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintStruct
        {
            public IntPtr DC;
            public int Erase;
            public Rect Bounds;
            public int Restore, Update;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct paint);
        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct paint);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, ref Rect lParam);
    }
}
