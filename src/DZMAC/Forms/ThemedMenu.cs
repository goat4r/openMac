using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Win32 menus always use the Windows menu colours. Draw them only while a palette is in use, so the ordinary light
    // window keeps its native menu.
    internal sealed class ThemedMenu
    {
        private const int CheckWidth = 22;
        private const int ArrowWidth = 16;
        private readonly MainMenu _menu;
        private readonly HashSet<MenuItem> _known = new HashSet<MenuItem>();
        private readonly BarLine _line = new BarLine();
        private IntPtr _brush;

        internal ThemedMenu(MainMenu menu)
        {
            _menu = menu;
            menu.Disposed += (_, _) => FreeBrush();
        }

        internal void Apply(Form form)
        {
            var styled = DesktopTheme.IsStyled;
            foreach (MenuItem item in _menu.MenuItems) Prepare(item, styled);

            var old = _brush;
            _brush = styled ? CreateSolidBrush(ColorTranslator.ToWin32(DesktopTheme.Surface)) : IntPtr.Zero;
            var info = new MenuInfo
            {
                Size = Marshal.SizeOf(typeof(MenuInfo)),
                Mask = 0x2 | unchecked((int)0x80000000), // MIM_BACKGROUND | MIM_APPLYTOSUBMENUS
                Background = _brush
            };
            SetMenuInfo(_menu.Handle, ref info);
            if (old != IntPtr.Zero) DeleteObject(old);
            if (!form.IsHandleCreated) return;
            _line.Attach(form.Handle);
            DrawMenuBar(form.Handle);
            _line.Draw();
        }

        // Windows draws a light line between the menu bar and the window contents. It is outside every control.
        private sealed class BarLine : NativeWindow
        {
            internal void Attach(IntPtr window)
            {
                if (Handle == window) return;
                if (Handle != IntPtr.Zero) ReleaseHandle();
                AssignHandle(window);
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg is 0x0085 or 0x0086 /* WM_NCPAINT, WM_NCACTIVATE */) Draw();
            }

            internal void Draw()
            {
                if (Handle == IntPtr.Zero || !DesktopTheme.IsStyled || !IsWindowVisible(Handle) || IsIconic(Handle)) return;
                var client = default(Point);
                if (!GetWindowRect(Handle, out var frame) || !GetClientRect(Handle, out var inside) || !ClientToScreen(Handle, ref client)) return;
                var hdc = GetWindowDC(Handle);
                if (hdc == IntPtr.Zero) return;
                try
                {
                    using var g = Graphics.FromHdc(hdc);
                    using var brush = new SolidBrush(DesktopTheme.Surface);
                    g.FillRectangle(brush, client.X - frame.Left, client.Y - frame.Top - 1, inside.Right, 1);
                }
                finally { ReleaseDC(Handle, hdc); }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr hdc);

        private void Prepare(MenuItem item, bool styled)
        {
            if (_known.Add(item))
            {
                item.MeasureItem += Measure;
                item.DrawItem += Draw;
            }
            if (item.OwnerDraw != styled) item.OwnerDraw = styled;
            foreach (MenuItem child in item.MenuItems) Prepare(child, styled);
        }

        private bool OnBar(MenuItem item) => item.Parent == _menu;

        internal static string ShortcutText(MenuItem item) => item.ShowShortcut && item.Shortcut != Shortcut.None
            ? TypeDescriptor.GetConverter(typeof(Keys)).ConvertToString((Keys)(int)item.Shortcut) : string.Empty;

        private void Measure(object sender, MeasureItemEventArgs e)
        {
            var item = (MenuItem)sender;
            var font = SystemInformation.MenuFont;
            if (item.Text == "-")
            {
                e.ItemHeight = 7;
                e.ItemWidth = 1;
                return;
            }

            var size = TextRenderer.MeasureText(e.Graphics, item.Text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            if (OnBar(item))
            {
                e.ItemWidth = size.Width;
                e.ItemHeight = SystemInformation.MenuHeight;
                return;
            }

            var shortcut = ShortcutText(item);
            var extra = shortcut.Length == 0 ? 0 : 24 + TextRenderer.MeasureText(e.Graphics, shortcut, font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            e.ItemWidth = CheckWidth + size.Width + extra + ArrowWidth;
            e.ItemHeight = Math.Max(size.Height + 6, 22);
        }

        private void Draw(object sender, DrawItemEventArgs e)
        {
            var item = (MenuItem)sender;
            Paint(e.Graphics, e.Bounds, item, e.State, OnBar(item));
            // Windows draws its own submenu arrow afterwards in the Windows text colour. Keep it off this row.
            if (!OnBar(item) && item.IsParent)
            {
                var hdc = e.Graphics.GetHdc();
                try { ExcludeClipRect(hdc, e.Bounds.Left, e.Bounds.Top, e.Bounds.Right, e.Bounds.Bottom); }
                finally { e.Graphics.ReleaseHdc(hdc); }
            }
        }

        internal static void Paint(Graphics g, Rectangle bounds, MenuItem item, DrawItemState state, bool bar)
        {
            var active = (state & (DrawItemState.Selected | DrawItemState.HotLight)) != 0;
            var enabled = item.Enabled;
            using (var face = new SolidBrush(active && enabled ? DesktopTheme.Hover : DesktopTheme.Surface)) g.FillRectangle(face, bounds);
            if (item.Text == "-")
            {
                using var line = new Pen(DesktopTheme.Edge);
                var middle = bounds.Top + bounds.Height / 2;
                g.DrawLine(line, bounds.Left + CheckWidth, middle, bounds.Right - 4, middle);
                return;
            }

            var ink = enabled ? DesktopTheme.Text : DesktopTheme.Muted;
            var font = SystemInformation.MenuFont;
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            if ((state & DrawItemState.NoAccelerator) != 0) flags |= TextFormatFlags.HidePrefix;
            if (bar)
            {
                TextRenderer.DrawText(g, item.Text, font, bounds, ink, flags | TextFormatFlags.HorizontalCenter);
                return;
            }

            var area = Rectangle.FromLTRB(bounds.Left + CheckWidth, bounds.Top, bounds.Right - ArrowWidth, bounds.Bottom);
            TextRenderer.DrawText(g, item.Text, font, area, ink, flags);
            var shortcut = ShortcutText(item);
            if (shortcut.Length > 0) TextRenderer.DrawText(g, shortcut, font, area, ink, flags | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
            if (item.Checked) DrawGlyph(g, new Rectangle(bounds.Left, bounds.Top, CheckWidth, bounds.Height), item.RadioCheck ? "\u25CF" : "\u2713", ink);
            if (item.IsParent) DrawGlyph(g, new Rectangle(bounds.Right - ArrowWidth, bounds.Top, ArrowWidth, bounds.Height), "\u203A", ink);
        }

        private static void DrawGlyph(Graphics g, Rectangle area, string glyph, Color ink)
        {
            using var font = new Font("Segoe UI Symbol", 9f);
            TextRenderer.DrawText(g, glyph, font, area, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        private void FreeBrush()
        {
            if (_brush != IntPtr.Zero) DeleteObject(_brush);
            _brush = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MenuInfo
        {
            public int Size, Mask, Style, MaxHeight;
            public IntPtr Background;
            public int HelpId;
            public IntPtr Data;
        }

        [DllImport("user32.dll")] private static extern bool SetMenuInfo(IntPtr menu, ref MenuInfo info);
        [DllImport("user32.dll")] private static extern bool DrawMenuBar(IntPtr window);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int color);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
        [DllImport("gdi32.dll")] private static extern int ExcludeClipRect(IntPtr hdc, int left, int top, int right, int bottom);
    }
}