using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Controls
{
    /// <summary>
    ///     A checked list drawn like TMAC's MSCOMCTL list (frmImportExportPresets, VM pixels December 7), the same way the
    ///     main window's connection grid is drawn:
    ///     <list type="bullet">
    ///         <item>17 px row slots directly under the header, with a (240,240,240) grid line along the top of each;</item>
    ///         <item>a 13 x 13 check box at (4,2) in the slot and the text 20 px in, in the raster MS Sans Serif;</item>
    ///         <item>the selection from x = 18 (Highlight when focused, button face when not) and the XOR focus rectangle.</item>
    ///     </list>
    ///     comctl32 v6 would draw the box and the text one pixel lower.
    /// </summary>
    internal sealed class TmacCheckList : ListView
    {
        private const int RowHeight = 17;
        private static readonly string[] TickRows = { "      #", "     ##", "#   ###", "## ###", "#####", " ###", "  #" };

        public TmacCheckList()
        {
            OwnerDraw = true;
            View = View.Details;
            CheckBoxes = true;
            GridLines = false;
            FullRowSelect = true;
            HideSelection = false;
            MultiSelect = false;
            UseCompatibleStateImageBehavior = false;
        }

        private HeaderLayout? _header;

        /// <summary>The first row slot starts directly under the header: the list's own layout leaves 2 px more.</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var header = SendMessage(Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero)
            {
                _header?.ReleaseHandle();
                _header = new HeaderLayout(-2);
                _header.AssignHandle(header);
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027 /* NOSIZE | NOMOVE | NOZORDER | FRAMECHANGED */);
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _header?.ReleaseHandle();
            _header = null;
            base.OnHandleDestroyed(e);
        }

        private sealed class HeaderLayout : NativeWindow
        {
            private readonly int _offset;

            public HeaderLayout(int offset) => _offset = offset;

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x1205 /* HDM_LAYOUT */ && m.LParam != IntPtr.Zero)
                {
                    var rect = Marshal.ReadIntPtr(m.LParam);
                    Marshal.WriteInt32(rect, 4, Marshal.ReadInt32(rect, 4) + _offset);
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e) => e.DrawDefault = true;

        protected override void OnDrawItem(DrawListViewItemEventArgs e) => e.DrawDefault = false;

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            var area = e.Bounds;
            area.Width = Math.Min(area.Width, e.Header.Width);
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            var selected = e.Item.Selected;
            var focused = selected && Focused;
            var background = focused ? DesktopTheme.Selection : selected ? DesktopTheme.Raised : DesktopTheme.Field;
            var foreground = focused ? SystemColors.HighlightText : DesktopTheme.IsDark ? DesktopTheme.Text : SystemColors.WindowText;
            using (var fill = new SolidBrush(background))
            {
                e.Graphics.FillRectangle(fill, area);
            }

            var textLeft = area.Left + 6;
            if (e.ColumnIndex == 0)
            {
                if (selected)
                {
                    using var gutter = new SolidBrush(DesktopTheme.Field);
                    e.Graphics.FillRectangle(gutter, area.Left, area.Top, 18, area.Height);
                }

                var box = new Rectangle(area.Left + 4, area.Top + 2, 13, 13);
                using (var frame = new Pen(Color.FromArgb(128, 128, 128)))
                {
                    using var boxFill = new SolidBrush(DesktopTheme.IsDark ? DesktopTheme.Raised : Color.White);
                    e.Graphics.FillRectangle(boxFill, box);
                    e.Graphics.DrawRectangle(frame, box.X, box.Y, 12, 12);
                    e.Graphics.DrawRectangle(frame, box.X + 1, box.Y + 1, 10, 10);
                }

                if (e.Item.Checked)
                {
                    using var tick = new SolidBrush(DesktopTheme.IsDark ? DesktopTheme.Accent : Color.Black);
                    for (var row = 0; row < TickRows.Length; row++)
                    {
                        for (var col = 0; col < TickRows[row].Length; col++)
                        {
                            if (TickRows[row][col] == '#')
                            {
                                e.Graphics.FillRectangle(tick, box.X + 3 + col, box.Y + 3 + row, 1, 1);
                            }
                        }
                    }
                }

                textLeft = area.Left + 20;
            }

            var hdc = e.Graphics.GetHdc();
            try
            {
                var old = SelectObject(hdc, TmacDialog.RasterFont);
                SetBkMode(hdc, 1);
                SetTextColor(hdc, ColorTranslator.ToWin32(foreground));
                var rect = new RECT { left = textLeft, top = area.Top, right = area.Right - 6, bottom = area.Bottom };
                DrawTextW(hdc, e.SubItem.Text, -1, ref rect, 0x4 /* VCENTER */ | 0x20 /* SINGLELINE */ | 0x800 /* NOPREFIX */);
                SelectObject(hdc, old);
            }
            finally
            {
                e.Graphics.ReleaseHdc(hdc);
            }
        }

        protected override void OnItemChecked(ItemCheckedEventArgs e)
        {
            base.OnItemChecked(e);
            Invalidate(e.Item.Bounds);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x000F /* WM_PAINT */ && IsHandleCreated)
            {
                DrawGridAndFocus();
            }
        }

        private void DrawGridAndFocus()
        {
            var top = Items.Count > 0 ? GetItemRect(0).Top : RowHeight;
            var columnsRight = 0;
            foreach (ColumnHeader column in Columns)
            {
                columnsRight += column.Width;
            }

            using var g = CreateGraphics();
            if (Focused && FocusedItem is { } focusedItem && focusedItem.Selected)
            {
                var rowTop = GetItemRect(focusedItem.Index).Top;
                var hdc = g.GetHdc();
                try
                {
                    TmacFocus.Draw(hdc, 18, rowTop, columnsRight - 1, rowTop + RowHeight - 1);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            using var pen = new Pen(DesktopTheme.Grid);
            var width = ClientSize.Width;
            var height = ClientSize.Height;
            for (var y = top; y < height; y += RowHeight)
            {
                g.DrawLine(pen, 0, y, width - 1, y);
            }

            var x = 0;
            foreach (ColumnHeader column in Columns)
            {
                x += column.Width;
                g.DrawLine(pen, x, top, x, height - 1);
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
