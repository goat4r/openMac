using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    /// <summary>
    ///     Makes a plain list view draw like TMAC's MSCOMCTL lists: rows in a native font (Windows Forms' own custom draw
    ///     selects its GDI+ font, which cannot be TMAC's raster MS Sans Serif) and the first row moved up to sit directly
    ///     under the header, as measured in the VM.
    /// </summary>
    internal sealed class TmacListPainter : NativeWindow
    {
        private const int WM_REFLECT_NOTIFY = 0x204E;
        private const int NM_CUSTOMDRAW = -12;
        private const int CDDS_PREPAINT = 0x1;
        private const int CDDS_ITEMPREPAINT = 0x10001;
        private const int CDDS_ITEMPOSTPAINT = 0x10002;
        private const int LVM_GETHEADER = 0x101F;
        private readonly IntPtr _font;
        private readonly int _rowOffset;
        private HeaderWindow? _header;
        private bool _swallowedRightDown;

        public TmacListPainter(ListView list, IntPtr font, int rowOffset)
        {
            _font = font;
            _rowOffset = rowOffset;
            list.HandleCreated += (_, _) => Attach(list);
            list.HandleDestroyed += (_, _) => { _header?.ReleaseHandle(); ReleaseHandle(); };
            if (list.IsHandleCreated)
            {
                Attach(list);
            }
        }

        private void Attach(ListView list)
        {
            AssignHandle(list.Handle);
            var header = SendMessage(list.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero && _rowOffset != 0)
            {
                _header = new HeaderWindow(_rowOffset);
                _header.AssignHandle(header);
                // Re-run the layout with the offset.
                SetWindowPos(list.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027 /* NOSIZE|NOMOVE|NOZORDER|FRAMECHANGED */);
            }
        }

        protected override void WndProc(ref Message m)
        {
            // MSCOMCTL keeps the selection when the right button goes down below the rows; the common control clears it.
            // Take the focus only, so the button-up still opens the popup menu (VM, December 7).
            if (m.Msg == 0x0204 /* WM_RBUTTONDOWN */ && Control.FromHandle(Handle) is ListView list)
            {
                var x = (short)(m.LParam.ToInt64() & 0xFFFF);
                var y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                if (list.GetItemAt(x, y) is null)
                {
                    list.Focus();
                    _swallowedRightDown = true;
                    m.Result = IntPtr.Zero;
                    return;
                }
            }

            // The list only turns a right click into WM_CONTEXTMENU after its own button-down handling.
            if (m.Msg == 0x0205 /* WM_RBUTTONUP */ && _swallowedRightDown)
            {
                _swallowedRightDown = false;
                var cursor = Cursor.Position;
                SendMessage(Handle, 0x007B /* WM_CONTEXTMENU */, Handle, new IntPtr((cursor.Y << 16) | (cursor.X & 0xFFFF)));
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == WM_REFLECT_NOTIFY && Marshal.ReadInt32(m.LParam, IntPtr.Size * 2) == NM_CUSTOMDRAW)
            {
                var stage = Marshal.ReadInt32(m.LParam, IntPtr.Size * 3);
                if (stage == CDDS_PREPAINT)
                {
                    m.Result = (IntPtr)0x20; // CDRF_NOTIFYITEMDRAW
                    return;
                }

                var hdcOffset = IntPtr.Size * 4;
                var itemSpecOffset = hdcOffset + IntPtr.Size + 16;
                var stateOffset = itemSpecOffset + IntPtr.Size;
                if (stage == CDDS_ITEMPREPAINT)
                {
                    var hdc = Marshal.ReadIntPtr(m.LParam, hdcOffset);
                    SelectObject(hdc, _font);
                    var result = 0x2; // CDRF_NEWFONT
                    // MSCOMCTL draws the focus rectangle one pixel higher than this list would: suppress the native one
                    // (clear CDIS_FOCUS) and draw TMAC's after the item.
                    var state = Marshal.ReadInt32(m.LParam, stateOffset);
                    if ((state & 0x10) != 0)
                    {
                        Marshal.WriteInt32(m.LParam, stateOffset, state & ~0x10);
                        result |= 0x10; // CDRF_NOTIFYPOSTPAINT
                    }

                    m.Result = (IntPtr)result;
                    return;
                }

                if (stage == CDDS_ITEMPOSTPAINT && GetFocus() == Handle)
                {
                    var hdc = Marshal.ReadIntPtr(m.LParam, hdcOffset);
                    var index = Marshal.ReadIntPtr(m.LParam, itemSpecOffset);
                    var label = new RECT { left = 2 /* LVIR_LABEL */ };
                    var bounds = new RECT { left = 0 /* LVIR_BOUNDS */ };
                    SendMessage(Handle, 0x100E /* LVM_GETITEMRECT */, index, ref label);
                    SendMessage(Handle, 0x100E, index, ref bounds);
                    TmacFocus.Draw(hdc, label.left, bounds.top - 1, bounds.right - 1, bounds.bottom - 2);
                    m.Result = IntPtr.Zero;
                    return;
                }

                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        private sealed class HeaderWindow : NativeWindow
        {
            private const int HDM_LAYOUT = 0x1205;
            private readonly int _offset;

            public HeaderWindow(int offset) => _offset = offset;

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == HDM_LAYOUT && m.LParam != IntPtr.Zero)
                {
                    var rect = Marshal.ReadIntPtr(m.LParam);
                    Marshal.WriteInt32(rect, 4, Marshal.ReadInt32(rect, 4) + _offset);
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, ref RECT rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetFocus();

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    }
}
