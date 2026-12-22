using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ThemedScrollBarTests : WinFormsTest
{
    private sealed class RecreatingList : ListView
    {
        internal void Recreate() => RecreateHandle();
    }

    private sealed class Surface : Form
    {
        protected override bool ShowWithoutActivation => true;

        public Surface()
        {
            ShowInTaskbar = false;
            Opacity = 0;
            ClientSize = new Size(400, 240);
        }
    }

    // The palette windows are siblings at the HWND level only, outside the managed layout.
    private static IEnumerable<Control> Faces(Control parent)
    {
        for (var child = GetWindow(parent.Handle, 5); child != IntPtr.Zero; child = GetWindow(child, 2))
            if (Control.FromHandle(child) is { Parent: null } face) yield return face;
    }

    private static int ThumbStart(Control face)
    {
        using var pixels = new Bitmap(face.Width, face.Height);
        face.DrawToBitmap(pixels, face.ClientRectangle);
        var vertical = face.Height > face.Width;
        return Enumerable.Range(0, vertical ? pixels.Height : pixels.Width).First(i =>
            pixels.GetPixel(vertical ? face.Width / 2 : i, vertical ? i : face.Height / 2).ToArgb() == DesktopTheme.Muted.ToArgb());
    }

    private static void CheckClipping(Control target, Control face)
    {
        var rect = target.Bounds;
        var x = face.Left - rect.Left + face.Width / 2;
        var y = face.Top - rect.Top + face.Height / 2;
        var dc = GetWindowDC(target.Handle);
        try
        {
            Assert.IsTrue(PtVisible(dc, 5, 5), target.GetType().Name + " client should be visible");
            Assert.IsFalse(PtVisible(dc, x, y), target.GetType().Name + " paints behind bar");
        }
        finally { ReleaseDC(target.Handle, dc); }
    }

    [STATestMethod]
    public void NativeEditKeepsItsScrollRangeAndSelectionAcrossPaletteSwitches()
    {
        if (SystemInformation.HighContrast) return;
        using var form = new Surface();
        var edit = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            Lines = Enumerable.Range(1, 100).Select(i => $"Line {i}").ToArray() };
        form.Controls.Add(edit);
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        try
        {
            form.Show();
            var handle = edit.Handle;
            var original = edit.Bounds;
            edit.Select(5, 2);
            int FirstLine() => SendMessageW(handle, 0x00CE, IntPtr.Zero, IntPtr.Zero).ToInt32();
            void Scroll(int action) => SendMessageW(handle, 0x115, (IntPtr)action, IntPtr.Zero);
            DesktopTheme.WindowsColorsAreDark = () => true;
            foreach (var dark in new[] { false, true })
            {
                DesktopTheme.PreferDark = dark;
                DesktopTheme.Apply(form);
                DesktopTheme.Apply(form);
                Assert.AreEqual(1, form.Controls.Count);
                var face = Faces(form).Single();
                Assert.AreEqual((IntPtr)(-1), SendMessageW(face.Handle, 0x84, IntPtr.Zero, IntPtr.Zero));
                Assert.AreEqual(SystemInformation.VerticalScrollBarWidth, face.Width);
                var point = face.PointToScreen(new Point(face.Width / 2, face.Height / 2));
                Assert.AreEqual(face.Bounds, form.RectangleToClient(face.RectangleToScreen(face.ClientRectangle)));
                Assert.AreEqual((IntPtr)7 /* HTVSCROLL */, SendMessageW(edit.Handle, 0x84, IntPtr.Zero,
                    (IntPtr)((point.Y << 16) | (point.X & 0xffff))));
                CheckClipping(edit, face);
                Scroll(6); // SB_TOP
                Assert.AreEqual(0, FirstLine());
                var start = ThumbStart(face);
                Scroll(3); // SB_PAGEDOWN
                Assert.IsTrue(FirstLine() > 1);
                var middle = ThumbStart(face);
                Scroll(7); // SB_BOTTOM
                Assert.IsTrue(FirstLine() > 70);
                var end = ThumbStart(face);
                Assert.IsTrue(start < middle && middle < end, $"{start}, {middle}, {end}");
                SendMessageW(handle, 0x020A /* WM_MOUSEWHEEL */, (IntPtr)(120 << 16), IntPtr.Zero);
                if (SystemInformation.MouseWheelScrollLines != 0) Assert.IsTrue(ThumbStart(face) < end);
                Scroll(5 | (49 << 16)); // SB_THUMBTRACK
                Assert.AreEqual(49, FirstLine());
                Assert.IsTrue(ThumbStart(face) > middle && ThumbStart(face) < end, "The thumb should follow tracking.");
                Scroll(4 | (24 << 16)); // SB_THUMBPOSITION
                Assert.AreEqual(24, FirstLine());
                Assert.AreEqual(handle, edit.Handle);
                Assert.AreEqual(original, edit.Bounds);
                Assert.AreEqual(5, edit.SelectionStart);
                Assert.AreEqual(2, edit.SelectionLength);
            }

            var last = FirstLine();
            DesktopTheme.WindowsColorsAreDark = () => false;
            DesktopTheme.PreferDark = false;
            DesktopTheme.Apply(form);
            Assert.IsFalse(Faces(form).Any());
            Assert.AreEqual(last, FirstLine());
            Assert.AreEqual(ScrollBars.Vertical, edit.ScrollBars);
            Assert.AreEqual(handle, edit.Handle);
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
    }

    [STATestMethod]
    public void ShortDetailsCanChangeTextWithoutMovingOrAddingLayoutCells()
    {
        if (SystemInformation.HighContrast) return;
        using var form = new Surface();
        var table = new TableLayoutPanel { Dock = DockStyle.Top, Height = 43, RowCount = 1, ColumnCount = 1 };
        var detail = new TextBox { Dock = DockStyle.Fill, Margin = Padding.Empty, ScrollBars = ScrollBars.Vertical,
            ReadOnly = true, Multiline = true, Text = "No records." };
        table.Controls.Add(detail);
        form.Controls.Add(table);
        var previous = DesktopTheme.PreferDark;
        try
        {
            form.Show();
            var original = detail.Bounds;
            DesktopTheme.PreferDark = true;
            DesktopTheme.Apply(form);
            var face = Faces(table).Single();
            CheckClipping(detail, face);
            detail.Text = new string('W', 500);
            Assert.AreEqual(1, table.Controls.Count);
            Assert.AreEqual(original, detail.Bounds);
            Assert.IsTrue(original.Contains(Faces(table).Single().Bounds));
            detail.Hide();
            Assert.IsFalse(Faces(table).Any());
            detail.Show();
            CheckClipping(detail, Faces(table).Single());
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void ListAndGridUseNativeBarPositionsAfterResizeAndRecreation()
    {
        if (SystemInformation.HighContrast) return;
        using var form = new Surface();
        var list = new RecreatingList { View = View.Details, Dock = DockStyle.Left, Width = 190 };
        list.Columns.Add("Name", 320);
        var grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false };
        grid.Columns.Add("Name", "Name");
        for (var i = 0; i < 70; i++)
        {
            list.Items.Add("Row " + i);
            grid.Rows.Add("Row " + i);
        }
        form.Controls.AddRange(new Control[] { grid, list });
        var previous = DesktopTheme.PreferDark;
        try
        {
            DesktopTheme.PreferDark = true;
            DesktopTheme.Apply(form);
            form.Show();
            form.Refresh();
            Control Vertical(Control parent) => Faces(parent).Single(f => f.Height > f.Width);
            var vertical = Vertical(form);
            var horizontal = Faces(form).Single(f => f.Width > f.Height);
            var gridBar = Vertical(grid);
            Assert.AreEqual(grid.Controls.OfType<VScrollBar>().Single().Bounds, gridBar.Bounds);
            Assert.IsTrue(horizontal.Right <= vertical.Left);
            Assert.AreEqual(vertical.Bottom, horizontal.Bottom);
            Assert.AreEqual(SystemInformation.VerticalScrollBarWidth, vertical.Width);
            Assert.IsTrue(list.Bounds.Contains(vertical.Bounds));
            var before = ThumbStart(vertical);
            var gridBefore = ThumbStart(gridBar);
            CheckClipping(list, vertical);
            CheckClipping(list, horizontal);
            var left = ThumbStart(horizontal);
            SendMessageW(list.Handle, 0x114 /* WM_HSCROLL */, (IntPtr)3 /* SB_PAGERIGHT */, IntPtr.Zero);
            Assert.IsTrue(ThumbStart(horizontal) > left);
            list.Items[0].Focused = true;
            SendMessageW(list.Handle, 0x100 /* WM_KEYDOWN */, (IntPtr)Keys.End, IntPtr.Zero);
            grid.FirstDisplayedScrollingRowIndex = 35;
            Assert.IsTrue(ThumbStart(vertical) > before);
            Assert.IsTrue(ThumbStart(gridBar) > gridBefore);
            list.EnsureVisible(0);
            Assert.AreEqual(before, ThumbStart(vertical));
            var oldHeight = vertical.Height;
            form.Height += 80;
            Assert.IsTrue(Vertical(form).Height > oldHeight, "Vertical bar height should follow resizing.");
            list.Recreate();
            form.Refresh();
            Assert.IsTrue(vertical.IsDisposed && horizontal.IsDisposed, "The old list scroll bars should be disposed.");
            Assert.AreEqual(2, Faces(form).Count());
            CheckClipping(list, Vertical(form));
            list.Items.Clear();
            list.Columns[0].Width = 80;
            form.Refresh();
            Assert.IsFalse(Faces(form).Any());
            DesktopTheme.PreferDark = false;
            DesktopTheme.Apply(form);
            Assert.IsFalse(Faces(grid).Any());
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr window);
    [DllImport("gdi32.dll")] private static extern bool PtVisible(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
