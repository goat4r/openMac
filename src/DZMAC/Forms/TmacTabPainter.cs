using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    /// <summary>
    ///     Paints a tab control like TMAC's SSTab (VM pixels, December 7), in the control's own coordinates:
    ///     tabs at x 2-67, 68-132 and 133-181 with a white left edge, a white top line at y = 2 and a grey (160) and dark
    ///     (100) right edge; the selected tab is 2 px wider on each side and raised to y = 0; the frame is a white left and
    ///     top line (the top at y = 20, open under the selected tab) and grey and dark lines on the right and bottom.
    ///     Captions are drawn in MS Sans Serif, one pixel higher on the selected tab.
    /// </summary>
    internal sealed class TmacTabPainter : NativeWindow
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;
        private const int WM_LBUTTONDOWN = 0x0201;
        /// <summary>The main window's SSTab: Information, IP Address, Presets.</summary>
        public static readonly (int Left, int Right, int TextLeft)[] MainTabs = { (2, 67, 9), (68, 132, 77), (133, 181, 142) };

        /// <summary>frmCreatePreset's SSTab: MAC Address &amp; HTTP Proxy, Internet Protocol v4, Internet Protocol v6.</summary>
        public static readonly (int Left, int Right, int TextLeft)[] PresetTabs = { (2, 149, 9), (150, 256, 159), (257, 363, 266) };

        private readonly (int Left, int Right, int TextLeft)[] Tabs;
        private static readonly Color Shadow = Color.FromArgb(160, 160, 160);
        private static readonly Color Dark = Color.FromArgb(100, 100, 100);
        private readonly TabControl _tabs;
        private readonly IntPtr _font;

        public TmacTabPainter(TabControl tabs, IntPtr font, (int Left, int Right, int TextLeft)[]? layout = null)
        {
            Tabs = layout ?? MainTabs;
            _tabs = tabs;
            _font = font;
            tabs.HandleCreated += (_, _) => AssignHandle(tabs.Handle);
            tabs.HandleDestroyed += (_, _) => ReleaseHandle();
            tabs.SelectedIndexChanged += (_, _) => tabs.Invalidate();
            tabs.GotFocus += (_, _) => tabs.Invalidate(new Rectangle(0, 0, tabs.Width, 21));
            tabs.LostFocus += (_, _) => tabs.Invalidate(new Rectangle(0, 0, tabs.Width, 21));
            if (tabs.IsHandleCreated)
            {
                AssignHandle(tabs.Handle);
            }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_ERASEBKGND:
                    m.Result = (IntPtr)1;
                    return;
                case WM_PAINT:
                    var ps = new PAINTSTRUCT();
                    var hdc = BeginPaint(m.HWnd, ref ps);
                    try
                    {
                        Paint(hdc);
                    }
                    finally
                    {
                        EndPaint(m.HWnd, ref ps);
                    }

                    m.Result = IntPtr.Zero;
                    return;
                case WM_LBUTTONDOWN:
                    var x = (short)(m.LParam.ToInt32() & 0xFFFF);
                    var y = (short)((m.LParam.ToInt32() >> 16) & 0xFFFF);
                    var selected = _tabs.SelectedIndex;
                    if (selected >= 0 && selected < Tabs.Length && y >= 0 && y < 20)
                    {
                        var (left, right) = Bounds(selected);
                        if (x >= left && x <= right)
                        {
                            _tabs.Focus();
                            return;
                        }
                    }

                    for (var i = 0; i < Tabs.Length && i < _tabs.TabCount; i++)
                    {
                        var (left, right) = Bounds(i);
                        if (x >= left && x <= right && y >= 2 && y < 20)
                        {
                            _tabs.SelectedIndex = i;
                            _tabs.Focus();
                            return;
                        }
                    }
                    break;
            }

            base.WndProc(ref m);
        }

        private (int Left, int Right) Bounds(int index)
        {
            var (left, right, _) = Tabs[index];
            return index == _tabs.SelectedIndex ? (left - 2, right + 2) : (left, right);
        }

        private void Paint(IntPtr hdc)
        {
            using var g = Graphics.FromHdc(hdc);
            var width = _tabs.Width;
            var height = _tabs.Height;
            var selected = _tabs.SelectedIndex;
            using var white = new Pen(DesktopTheme.IsDark ? DesktopTheme.Edge : Color.White);
            using var shadow = new Pen(DesktopTheme.IsDark ? DesktopTheme.Field : Shadow);
            using var dark = new Pen(DesktopTheme.IsDark ? DesktopTheme.Edge : Dark);
            using (var face = new SolidBrush(DesktopTheme.Surface))
            {
                // Everything outside the page area; the pages paint themselves inside.
                var page = _tabs.DisplayRectangle;
                g.FillRectangle(face, 0, 0, width, page.Top);
                g.FillRectangle(face, 0, page.Top, page.Left, height - page.Top);
                g.FillRectangle(face, page.Right, page.Top, width - page.Right, height - page.Top);
                g.FillRectangle(face, page.Left, page.Bottom, page.Width, height - page.Bottom);
            }

            // Frame.
            g.DrawLine(white, 0, 20, 0, height - 2);
            g.DrawLine(shadow, width - 2, 21, width - 2, height - 2);
            g.DrawLine(dark, width - 1, 20, width - 1, height - 1);
            g.DrawLine(shadow, 1, height - 2, width - 2, height - 2);
            g.DrawLine(dark, 0, height - 1, width - 1, height - 1);

            var (selLeft, selRight) = selected >= 0 && selected < Tabs.Length ? Bounds(selected) : (-10, -10);
            for (var i = 0; i < Tabs.Length && i < _tabs.TabCount; i++)
            {
                if (i != selected)
                {
                    DrawTab(g, white, shadow, dark, i, false);
                }
            }

            if (selected >= 0 && selected < Tabs.Length)
            {
                DrawTab(g, white, shadow, dark, selected, true);
            }

            // The frame's top line, open under the selected tab.
            if (selLeft > 0)
            {
                g.DrawLine(white, 0, 20, selLeft, 20);
            }

            g.DrawLine(white, Math.Max(selRight + 1, 1), 20, width - 2, 20);

            g.Flush();
            var old = SelectObject(hdc, _font);
            SetBkMode(hdc, 1);
            var ink = ColorTranslator.ToWin32(DesktopTheme.Text);
            SetTextColor(hdc, ink);
            for (var i = 0; i < Tabs.Length && i < _tabs.TabCount; i++)
            {
                var top = i == selected ? 5 : 6;
                var rect = new RECT { left = Tabs[i].TextLeft, top = top, right = Tabs[i].Right, bottom = top + 13 };
                DrawTextW(hdc, _tabs.TabPages[i].Text.Replace("&&", "&"), -1, ref rect, 0x20 | 0x800);
            }

            SelectObject(hdc, old);
            if (_tabs.Focused && selected >= 0 && selected < Tabs.Length)
            {
                // SSTab's focus rectangle: black dots on pixels whose screen-relative parity is odd (not an XOR rectangle).
                for (var x = selLeft + 2; x <= selRight - 3; x++)
                {
                    foreach (var y in new[] { 2, 18 })
                    {
                        if (((x + y) & 1) == 1)
                        {
                            SetPixel(hdc, x, y, ink);
                        }
                    }
                }

                for (var y = 3; y < 18; y++)
                {
                    foreach (var x in new[] { selLeft + 2, selRight - 3 })
                    {
                        if (((x + y) & 1) == 1)
                        {
                            SetPixel(hdc, x, y, ink);
                        }
                    }
                }
            }
        }

        private void DrawTab(Graphics g, Pen white, Pen shadow, Pen dark, int index, bool isSelected)
        {
            var (left, right) = Bounds(index);
            var top = isSelected ? 0 : 2;
            var bottom = isSelected ? 20 : 19;
            using (var face = new SolidBrush(DesktopTheme.IsDark && !isSelected ? DesktopTheme.Field : DesktopTheme.Surface))
            {
                g.FillRectangle(face, left, top, right - left + 1, 20 - top);
            }

            g.DrawLine(white, left, top + 2, left, bottom);
            using var tip = new SolidBrush(white.Color);
            g.FillRectangle(tip, left + 1, top + 1, 1, 1);
            g.DrawLine(white, left + 2, top, right - 2, top);
            using (var corner = new SolidBrush(dark.Color))
            {
                g.FillRectangle(corner, right - 1, top + 1, 1, 1);
            }
            g.DrawLine(shadow, right - 1, top + 2, right - 1, bottom);
            g.DrawLine(dark, right, top + 2, right, bottom);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public RECT rcPaint;
            public bool fRestore;
            public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);

        [DllImport("gdi32.dll")]
        private static extern uint SetPixel(IntPtr hdc, int x, int y, int color);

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
