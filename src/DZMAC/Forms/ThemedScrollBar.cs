using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Keep Windows' scroll bars, including their hit testing, capture, auto-repeat and accessibility.
    // A clipped sibling window displays the same geometry in the palette. Painting in WM_NCPAINT
    // instead would race the native tracking loop, which can draw directly to the window DC.
    internal sealed class ThemedScrollBar : NativeWindow
    {
        private readonly Control _target;
        private Face? _vertical, _horizontal;

        internal ThemedScrollBar(Control target)
        {
            _target = target;
            target.HandleCreated += Attach;
            target.HandleDestroyed += Release;
            target.VisibleChanged += Refresh;
            if (target.IsHandleCreated) Attach(target, EventArgs.Empty);
        }

        private void Attach(object sender, EventArgs e)
        {
            AssignHandle(_target.Handle);
            Refresh(sender, e);
        }

        private void Release(object sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
            Clear();
        }

        private void Clear()
        {
            _vertical?.Dispose();
            _horizontal?.Dispose();
            _vertical = _horizontal = null;
        }

        internal void Detach()
        {
            _target.HandleCreated -= Attach;
            _target.HandleDestroyed -= Release;
            _target.VisibleChanged -= Refresh;
            Release(_target, EventArgs.Empty);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            switch (m.Msg)
            {
                case 0x000F: case 0x0085: // WM_PAINT, WM_NCPAINT
                case 0x0047: case 0x007D: // WM_WINDOWPOSCHANGED, WM_STYLECHANGED
                case 0x0114: case 0x0115: // WM_HSCROLL, WM_VSCROLL
                case 0x2114: case 0x2115: // reflected scroll messages from the grid
                case 0x020A: case 0x020E: // WM_MOUSEWHEEL, WM_MOUSEHWHEEL
                case 0x0100: case 0x000C: // WM_KEYDOWN, WM_SETTEXT
                case 0x00B6: case 0x00B7: // EM_LINESCROLL, EM_SCROLLCARET
                case 0x00E9: case 0x00E0: // SBM_SETSCROLLINFO, SBM_SETPOS
                case 0x1013: case 0x1014: // LVM_ENSUREVISIBLE, LVM_SCROLL
                    Refresh(_target, EventArgs.Empty);
                    break;
            }
        }

        private void Refresh(object sender, EventArgs e)
        {
            if (Handle == IntPtr.Zero || _target.Disposing || !_target.Visible ||
                _target.Parent is not { IsHandleCreated: true } parent || !DesktopTheme.IsStyled)
            {
                Clear();
                return;
            }

            // DataGridView uses child SCROLLBAR controls. EDIT and SysListView32 use the window frame.
            var child = _target is ScrollBar;
            var style = GetWindowLongW(Handle, -16 /* GWL_STYLE */);
            if ((style & 0x04000000 /* WS_CLIPSIBLINGS */) == 0)
            {
                Clear();
                return;
            }
            var vertical = child ? _target is VScrollBar : (style & 0x00200000) != 0;
            var horizontal = child ? _target is HScrollBar : (style & 0x00100000) != 0;
            Update(ref _vertical, parent, vertical, true, horizontal ? SystemInformation.HorizontalScrollBarHeight : 0);
            Update(ref _horizontal, parent, horizontal, false, 0);
        }

        private void Update(ref Face? face, Control parent, bool present, bool vertical, int corner)
        {
            var info = new BarInfo { Size = Marshal.SizeOf(typeof(BarInfo)) };
            var id = _target is ScrollBar ? -4 /* OBJID_CLIENT */ : vertical ? -5 : -6;
            if (!present || !GetScrollBarInfo(Handle, id, ref info) || (info.State & 0x8000 /* invisible */) != 0)
            {
                face?.Dispose();
                face = null;
                return;
            }

            var bounds = parent.RectangleToClient(Rectangle.FromLTRB(info.Left, info.Top, info.Right, info.Bottom + corner));
            if (face == null || face.Host != parent)
            {
                face?.Dispose();
                face = new Face(parent, vertical);
            }
            face.Display(bounds, info, corner);
        }

        private sealed class Face : Control
        {
            internal readonly Control Host;
            private readonly bool _vertical;
            private BarInfo _info;
            private int _corner;

            internal Face(Control parent, bool vertical)
            {
                Host = parent;
                _vertical = vertical;
                TabStop = false;
                SetStyle(ControlStyles.Selectable, false);
                SetStyle(ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
                DoubleBuffered = true;
            }

            // A native sibling only. Adding a control to the managed collection would change
            // TableLayoutPanel cell assignments, tab order and the existing controls' anchors.
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Parent = Host.Handle;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0084 /* WM_NCHITTEST */)
                {
                    m.Result = (IntPtr)(-1); // HTTRANSPARENT: continue to the native bar underneath.
                    return;
                }
                base.WndProc(ref m);
            }

            internal void Display(Rectangle bounds, BarInfo info, int corner)
            {
                var changed = _info.ThumbStart != info.ThumbStart || _info.ThumbEnd != info.ThumbEnd ||
                    _info.Arrow != info.Arrow || _info.State != info.State || _corner != corner;
                _info = info;
                _corner = corner;
                if (!IsHandleCreated || Bounds != bounds)
                    SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x50 /* SHOWWINDOW | NOACTIVATE */);
                // Thumb tracking runs inside a native modal loop. Don't wait for the next idle paint.
                if (changed) Refresh();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(DesktopTheme.Surface);
                var length = (_vertical ? Height : Width) - _corner;
                var width = _vertical ? Width : Height;
                var arrow = _info.Arrow;
                Rectangle Slice(int start, int size) => _vertical
                    ? new Rectangle(0, start, width, size) : new Rectangle(start, 0, size, width);
                using var button = new SolidBrush(DesktopTheme.Raised);
                using var ink = new SolidBrush((_info.State & 1) == 0 ? DesktopTheme.Text : DesktopTheme.Muted);
                if (arrow >= 5)
                {
                    g.FillRectangle(button, Slice(0, arrow));
                    g.FillRectangle(button, Slice(length - arrow, arrow));
                    for (var i = 0; i < 4; i++)
                    {
                        var pos = arrow / 2 - 2 + i;
                        var cross = width / 2 - i;
                        var span = 2 * i + 1;
                        if (_vertical)
                        {
                            g.FillRectangle(ink, cross, pos, span, 1);
                            g.FillRectangle(ink, cross, length - 1 - pos, span, 1);
                        }
                        else
                        {
                            g.FillRectangle(ink, pos, cross, 1, span);
                            g.FillRectangle(ink, length - 1 - pos, cross, 1, span);
                        }
                    }
                }
                if (_info.ThumbEnd <= _info.ThumbStart) return;
                var thumb = Slice(_info.ThumbStart, _info.ThumbEnd - _info.ThumbStart);
                thumb.Inflate(_vertical ? -2 : 0, _vertical ? 0 : -2);
                using var fill = new SolidBrush(DesktopTheme.Muted);
                g.FillRectangle(fill, thumb);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BarInfo
        {
            public int Size, Left, Top, Right, Bottom, Arrow, ThumbStart, ThumbEnd, Reserved;
            public int State, FirstArrow, FirstPage, Thumb, LastPage, LastArrow;
        }

        [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern bool GetScrollBarInfo(IntPtr hwnd, int id, ref BarInfo info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);
    }
}
