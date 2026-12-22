using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ThemedMenuTests : WinFormsTest
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetMenuItemRect(IntPtr window, IntPtr menu, int position, out Rect bounds);

    [STATestMethod]
    public void MenuBarKeepsNativeWidthsAtStartupAndAcrossSwitches()
    {
        if (SystemInformation.HighContrast) return;
        static MainMenu CreateBar() => new MainMenu(new[] { "&File", "&Action", "&Options", "&Tools", "&Help" }
            .Select(name => new MenuItem(name, new[] { new MenuItem("Command") })).ToArray());

        static int[] Widths(Form window) => window.Menu!.MenuItems.Cast<MenuItem>().Select(item =>
        {
            Assert.IsTrue(GetMenuItemRect(window.Handle, window.Menu.Handle, item.Index, out var bounds));
            return bounds.Right - bounds.Left;
        }).ToArray();

        var previous = DesktopTheme.PreferDark;
        try
        {
            DesktopTheme.PreferDark = false;
            using var form = new Form { Width = 650, Menu = CreateBar() };
            var themed = new ThemedMenu(form.Menu);
            var native = Widths(form);
            var client = form.ClientSize;
            void Check(Form window)
            {
                var actual = Widths(window);
                for (var i = 0; i < native.Length; i++)
                    Assert.IsTrue(Math.Abs(actual[i] - native[i]) <= 1,
                        $"Expected [{string.Join(", ", native)}], got [{string.Join(", ", actual)}].");
            }

            foreach (var dark in new[] { false, true, false, true })
            {
                DesktopTheme.PreferDark = dark;
                themed.Apply(form);
                Check(form);
                Assert.AreEqual(client, form.ClientSize);
            }

            using var startup = new Form { Width = 650, Menu = CreateBar() };
            var startupTheme = new ThemedMenu(startup.Menu);
            startupTheme.Apply(startup);
            Check(startup);
            startup.Menu.MenuItems[2].Dispose();
            var replacement = new MenuItem("&Options", new[] { new MenuItem("New") });
            startup.Menu.MenuItems.Add(2, replacement);
            startupTheme.Apply();
            Assert.IsTrue(replacement.OwnerDraw);
            Assert.IsTrue(replacement.MenuItems[0].OwnerDraw);
            Check(startup);
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuInfo
    {
        public int Size, Mask, Style, MaxHeight;
        public IntPtr Background;
        public int HelpId;
        public IntPtr Data;
    }

    [DllImport("user32.dll")]
    private static extern bool GetMenuInfo(IntPtr menu, ref MenuInfo info);

    private static IntPtr Background(Menu menu)
    {
        var info = new MenuInfo { Size = Marshal.SizeOf<MenuInfo>(), Mask = 0x2 /* MIM_BACKGROUND */ };
        Assert.IsTrue(GetMenuInfo(menu.Handle, ref info));
        return info.Background;
    }

    [STATestMethod]
    public void PopupThemesLateItemsAndRebuiltSubmenusAndRestoresWindows()
    {
        if (SystemInformation.HighContrast) return;
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        try
        {
            using var menu = new ThemedContextMenu();
            var first = menu.MenuItems.Add("First");
            DesktopTheme.PreferDark = false;
            menu.PrepareForPopup();
            Assert.IsFalse(first.OwnerDraw);
            var native = Background(menu);

            var late = menu.MenuItems.Add("Late");
            var child = late.MenuItems.Add("Child");
            menu.Popup += (_, _) =>
            {
                if (child.MenuItems.Count > 0) child.MenuItems[0].Dispose();
                child.MenuItems.Add("Rebuilt");
            };
            foreach (var (dark, darkWindows) in new[] { (true, false), (true, false), (false, true), (false, false) })
            {
                DesktopTheme.PreferDark = dark;
                DesktopTheme.WindowsColorsAreDark = () => darkWindows;
                menu.PrepareForPopup();
                foreach (var item in new[] { first, late, child, child.MenuItems[0] })
                    Assert.AreEqual(dark || darkWindows, item.OwnerDraw, item.Text);
                var brush = Background(menu);
                Assert.AreEqual(dark || darkWindows, brush != native);
                Assert.AreEqual(brush, Background(child));
            }
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ItemInfo
    {
        public int Size, Mask, Type, State, Id;
        public IntPtr Submenu, Checked, Unchecked, Data, Text;
        public int Length;
        public IntPtr Bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MeasureItem
    {
        public int Type, Control, Id, Width, Height;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawItem
    {
        public int Type, Control, Id, Action, State;
        public IntPtr Menu, DC;
        public Rect Bounds;
        public IntPtr Data;
    }

    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")]
    private static extern bool GetMenuItemInfo(IntPtr menu, int position, bool byPosition, ref ItemInfo info);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, ref MeasureItem item);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, ref DrawItem item);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, IntPtr data);

    [STATestMethod]
    public void TrayOwnerMeasuresAndPaintsNestedCommandsWithoutChangingTheirIds()
    {
        if (SystemInformation.HighContrast) return;
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var tray = new ThemedContextMenu();
            using var owner = new NotificationArea.MenuOwner(tray);
            var pause = tray.MenuItems.Add("Pause");
            var leaf = pause.MenuItems.Add("For one hour");
            pause.Popup += (_, _) => pause.MenuItems.Add("Added on open");
            _ = tray.Handle;
            var info = new ItemInfo { Size = Marshal.SizeOf<ItemInfo>(), Mask = 0x22 /* MIIM_ID | MIIM_DATA */ };
            Assert.IsTrue(GetMenuItemInfo(pause.Handle, 0, true, ref info));
            var id = info.Id;
            Assert.IsTrue(id > 0);

            DesktopTheme.PreferDark = true;
            tray.PrepareForPopup();
            Assert.IsTrue(GetMenuItemInfo(pause.Handle, 0, true, ref info));
            Assert.AreEqual(id, info.Id);
            Assert.AreSame(leaf, NotificationArea.FindCommand(tray, id));
            Assert.IsFalse(owner.Visible);
            SendMessage(owner.Handle, 0x0117 /* WM_INITMENUPOPUP */, pause.Handle, IntPtr.Zero);
            Assert.IsTrue(pause.MenuItems[1].OwnerDraw);
            Assert.AreSame(leaf, NotificationArea.FindCommand(tray, id));
            Assert.IsTrue(GetMenuItemInfo(pause.Handle, 0, true, ref info));
            var measure = new MeasureItem { Type = 1, Id = id, Data = info.Data };
            SendMessage(owner.Handle, 0x002C /* WM_MEASUREITEM */, IntPtr.Zero, ref measure);
            Assert.IsTrue(measure.Width > 0 && measure.Height > 0);

            using var image = new Bitmap(measure.Width, measure.Height);
            using (var g = Graphics.FromImage(image))
            {
                var draw = new DrawItem
                {
                    Type = 1, Id = id, Data = info.Data, Menu = pause.Handle, Action = 1,
                    Bounds = new Rect { Right = image.Width, Bottom = image.Height }, DC = g.GetHdc()
                };
                try { SendMessage(owner.Handle, 0x002B /* WM_DRAWITEM */, IntPtr.Zero, ref draw); }
                finally { g.ReleaseHdc(draw.DC); }
            }
            Assert.AreEqual(DesktopTheme.Surface.ToArgb(), image.GetPixel(1, 1).ToArgb());
            pause.Enabled = false;
            Assert.IsNull(NotificationArea.FindCommand(tray, id));
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    private sealed class GridMenu : ContextMenuStrip
    {
        internal void OpenForTest() => OnOpening(new CancelEventArgs());
    }

    [STATestMethod]
    public void GridMenuRendererFollowsThePaletteAndReturnsToItsOriginalMode()
    {
        if (SystemInformation.HighContrast) return;
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var menu = new GridMenu();
            menu.Items.Add("Copy");
            var mode = menu.RenderMode;
            ThemedMenu.Attach(menu);
            DesktopTheme.PreferDark = true;
            menu.OpenForTest();
            using var image = new Bitmap(90, 30);
            using (var g = Graphics.FromImage(image))
                menu.Renderer.DrawToolStripBackground(new ToolStripRenderEventArgs(g, menu));
            Assert.AreEqual(DesktopTheme.Surface.ToArgb(), image.GetPixel(1, 1).ToArgb());
            DesktopTheme.PreferDark = false;
            menu.OpenForTest();
            Assert.AreEqual(mode, menu.RenderMode);
        }
        finally { DesktopTheme.PreferDark = previous; }
    }
}
