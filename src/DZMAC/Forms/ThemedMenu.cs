using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    // Apply after Popup handlers have finished changing visibility and rebuilding items.
    internal sealed class ThemedContextMenu : ContextMenu
    {
        private readonly ThemedMenu _theme;

        internal ThemedContextMenu(params MenuItem[] items) : base(items) => _theme = new ThemedMenu(this);

        protected override void OnPopup(EventArgs e)
        {
            base.OnPopup(e);
            _theme.Apply();
        }

        // TrackPopupMenuEx bypasses ContextMenu.Show.
        internal void PrepareForPopup() => OnPopup(EventArgs.Empty);
    }

    // Win32 menus always use the Windows menu colours. Draw them only while a palette is in use, so the ordinary light
    // window keeps its native menu.
    internal sealed class ThemedMenu
    {
        private const int CheckWidth = 22;
        private const int ArrowWidth = 16;
        private readonly Menu _menu;
        private readonly BarLine? _line;
        private int _barAdjustment;
        private IntPtr _brush;
        private int _brushColor;

        internal ThemedMenu(Menu menu)
        {
            _menu = menu;
            if (menu is MainMenu) _line = new BarLine();
            menu.Disposed += (_, _) => FreeBrush();
        }

        internal void Apply(Form? form = null)
        {
            var styled = DesktopTheme.IsStyled;
            var bar = _menu as MainMenu;
            var entering = styled && bar != null && bar.MenuItems.Cast<MenuItem>().Any(item => !item.OwnerDraw);
            if (entering) MeasureBarAdjustment();

            // Changing OwnerDraw redraws an attached bar after each item. Windows measures only the
            // first change and adds padding again to the other items' cached native widths.
            if (entering && bar?.GetForm() is { IsHandleCreated: true } owner && owner.Menu == bar)
            {
                owner.SuspendLayout();
                try
                {
                    owner.Menu = null;
                    Prepare(_menu, styled);
                }
                finally
                {
                    owner.Menu = bar;
                    owner.ResumeLayout(false);
                }
            }
            else Prepare(_menu, styled);

            ApplyBackground(styled);
            if (form == null || !form.IsHandleCreated || _line == null) return;
            _line.Attach(form.Handle);
            DrawMenuBar(form.Handle);
            _line.Draw();
        }

        // Depending on the Windows theme, a native heading and an owner-drawn one can have different
        // margins. Compare the same caption both ways on a hidden bar before sizing the real one.
        private void MeasureBarAdjustment()
        {
            _barAdjustment = 0;
            var item = new MenuItem("M");
            using var bar = new MainMenu(new[] { item });
            using var window = new Form { Menu = bar };
            if (!GetMenuItemRect(window.Handle, bar.Handle, 0, out var native)) return;
            item.MeasureItem += Measure;
            item.OwnerDraw = true;
            if (GetMenuItemRect(window.Handle, bar.Handle, 0, out var drawn))
                _barAdjustment = (native.Right - native.Left) - (drawn.Right - drawn.Left);
        }

        private void ApplyBackground(bool styled)
        {
            if (!styled && _brush == IntPtr.Zero) return;
            var color = ColorTranslator.ToWin32(DesktopTheme.Surface);
            var next = IntPtr.Zero;
            if (styled) next = _brush != IntPtr.Zero && _brushColor == color ? _brush : CreateSolidBrush(color);
            var info = new MenuInfo
            {
                Size = Marshal.SizeOf(typeof(MenuInfo)),
                Mask = 0x2 | unchecked((int)0x80000000), // MIM_BACKGROUND | MIM_APPLYTOSUBMENUS
                Background = next
            };
            // Reapply even an unchanged brush. A popup handler may have replaced a submenu handle.
            if (!SetMenuInfo(_menu.Handle, ref info))
            {
                if (next != _brush && next != IntPtr.Zero) DeleteObject(next);
                return;
            }
            if (next != _brush) FreeBrush();
            _brush = next;
            _brushColor = color;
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

        [DllImport("user32.dll")] private static extern bool GetMenuItemRect(IntPtr window, IntPtr menu, int position, out Rect rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr hdc);

        private void Prepare(Menu menu, bool styled)
        {
            foreach (MenuItem item in menu.MenuItems)
            {
                // The tray rebuilds its adapter submenu each time. Keep the handlers on the items
                // themselves so a replaced item can be collected immediately.
                if (styled && !item.OwnerDraw)
                {
                    item.MeasureItem += Measure;
                    item.DrawItem += Draw;
                    item.Popup += RefreshSubmenu;
                    item.OwnerDraw = true;
                }
                else if (!styled && item.OwnerDraw)
                {
                    item.OwnerDraw = false;
                    item.MeasureItem -= Measure;
                    item.DrawItem -= Draw;
                    item.Popup -= RefreshSubmenu;
                }
                Prepare(item, styled);
            }
        }

        private void RefreshSubmenu(object sender, EventArgs e)
        {
            var styled = DesktopTheme.IsStyled;
            Prepare((MenuItem)sender, styled);
            ApplyBackground(styled);
        }

        private static bool OnBar(MenuItem item) => item.Parent is MainMenu;

        internal static string ShortcutText(MenuItem item) => item.ShowShortcut && item.Shortcut != Shortcut.None
            ? TypeDescriptor.GetConverter(typeof(Keys)).ConvertToString((Keys)(int)item.Shortcut) : string.Empty;

        private void Measure(object sender, MeasureItemEventArgs e)
        {
            var item = (MenuItem)sender;
            if (item.Text == "-")
            {
                e.ItemHeight = 7;
                e.ItemWidth = 1;
                return;
            }

            using var font = SystemInformation.MenuFont;
            var size = TextRenderer.MeasureText(e.Graphics, item.Text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            if (OnBar(item))
            {
                e.ItemWidth = size.Width + _barAdjustment;
                e.ItemHeight = SystemInformation.MenuHeight;
                return;
            }

            var shortcut = ShortcutText(item);
            var extra = shortcut.Length == 0 ? 0 : 24 + TextRenderer.MeasureText(e.Graphics, shortcut, font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            e.ItemWidth = CheckWidth + size.Width + extra + ArrowWidth;
            e.ItemHeight = Math.Max(size.Height + 6, 22);
        }

        private static void Draw(object sender, DrawItemEventArgs e)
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
            using var font = SystemInformation.MenuFont;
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

        internal static void Attach(ContextMenuStrip menu)
        {
            var mode = menu.RenderMode;
            var renderer = new PopupRenderer();
            menu.Opening += (_, _) =>
            {
                if (DesktopTheme.IsStyled)
                {
                    if (menu.Renderer != renderer) menu.Renderer = renderer;
                }
                else if (menu.Renderer == renderer) menu.RenderMode = mode;
            };
        }

        private sealed class PopupRenderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using var face = new SolidBrush(DesktopTheme.Surface);
                e.Graphics.FillRectangle(face, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
                => ControlPaint.DrawBorder(e.Graphics, e.ToolStrip.ClientRectangle, DesktopTheme.Edge, ButtonBorderStyle.Solid);

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                using var face = new SolidBrush(e.Item.Selected && e.Item.Enabled ? DesktopTheme.Hover : DesktopTheme.Surface);
                e.Graphics.FillRectangle(face, new Rectangle(Point.Empty, e.Item.Size));
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
                => TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle,
                    e.Item.Enabled ? DesktopTheme.Text : DesktopTheme.Muted, e.TextFormat);

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using var line = new Pen(DesktopTheme.Edge);
                var y = e.Item.Height / 2;
                e.Graphics.DrawLine(line, CheckWidth, y, e.Item.Width - 4, y);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item.Enabled ? DesktopTheme.Text : DesktopTheme.Muted;
                base.OnRenderArrow(e);
            }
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