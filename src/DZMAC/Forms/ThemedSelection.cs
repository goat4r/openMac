using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Native lists use Windows colours for selection and, even with owner-drawn rows, the disabled background.
    internal sealed class ThemedSelection : NativeWindow
    {
        private readonly ListView _list;

        internal ThemedSelection(ListView list)
        {
            _list = list;
            list.HandleCreated += Attach;
            list.HandleDestroyed += Release;
            if (list.IsHandleCreated) Attach(list, EventArgs.Empty);
        }

        private void Attach(object sender, EventArgs e) => AssignHandle(_list.Handle);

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
            // Suppress the separate erase. Fill the list's own paint buffer before its rows and grid lines.
            if (m.Msg == 0x0014 /* WM_ERASEBKGND */ && !_list.Enabled && DesktopTheme.IsStyled)
            {
                m.Result = (IntPtr)1;
                return;
            }

            base.WndProc(ref m);
            if (m.Msg != 0x204E /* reflected WM_NOTIFY */ || !DesktopTheme.IsStyled ||
                Marshal.ReadInt32(m.LParam, IntPtr.Size * 2) != -12 /* NM_CUSTOMDRAW */) return;

            var stage = Marshal.ReadInt32(m.LParam, IntPtr.Size * 3);
            if (stage == 1 /* CDDS_PREPAINT */ && !_list.Enabled)
            {
                using var g = Graphics.FromHdc(Marshal.ReadIntPtr(m.LParam, IntPtr.Size * 4));
                using var face = new SolidBrush(DesktopTheme.Field);
                g.FillRectangle(face, _list.ClientRectangle);
                return;
            }
            if (stage != 0x10001 /* CDDS_ITEMPREPAINT */ || _list.OwnerDraw) return;

            // NMLVCUSTOMDRAW: the item state follows the device context, bounds and item number; the colours come last.
            var stateOffset = IntPtr.Size * 6 + 16;
            var state = Marshal.ReadInt32(m.LParam, stateOffset);
            var item = Marshal.ReadIntPtr(m.LParam, IntPtr.Size * 5 + 16).ToInt32();
            if (item < 0 || item >= _list.Items.Count) return;
            var selected = _list.Items[item].Selected;
            if (!selected && _list.Enabled) return;

            var focused = selected && _list.Focused;
            var shown = selected && (focused || !_list.HideSelection);
            var fill = focused ? DesktopTheme.Selection : shown ? DesktopTheme.Raised : _list.BackColor;
            var ink = focused ? DesktopTheme.SelectionText : _list.Enabled ? DesktopTheme.Text : DesktopTheme.Muted;
            Marshal.WriteInt32(m.LParam, stateOffset, state & ~0x1 /* CDIS_SELECTED */);
            Marshal.WriteInt32(m.LParam, stateOffset + IntPtr.Size * 2, ColorTranslator.ToWin32(ink));
            Marshal.WriteInt32(m.LParam, stateOffset + IntPtr.Size * 2 + 4, ColorTranslator.ToWin32(fill));
            m.Result = (IntPtr)(m.Result.ToInt64() | 0x2 /* CDRF_NEWFONT */);
        }
    }
}