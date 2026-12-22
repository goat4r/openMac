using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BrightIdeasSoftware;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ThemedControlTests : WinFormsTest
{
    private static void BothPalettes(Control control, Action check)
    {
        using var form = new Form();
        form.Controls.Add(control);
        if (SystemInformation.HighContrast) return;
        _ = form.Handle;
        _ = control.Handle;
        using var native = control.Enabled ? null : Render(control);
        var windows = DesktopTheme.WindowsColorsAreDark;
        var previous = DesktopTheme.PreferDark;
        try
        {
            DesktopTheme.WindowsColorsAreDark = () => true;
            foreach (var dark in new[] { true, false })
            {
                DesktopTheme.PreferDark = dark;
                DesktopTheme.Apply(form);
                check();
            }
            DesktopTheme.WindowsColorsAreDark = () => false;
            DesktopTheme.Apply(form);
            if (native != null)
            {
                using var restored = Render(control);
                for (var y = 0; y < native.Height; y++)
                    for (var x = 0; x < native.Width; x++)
                        Assert.AreEqual(native.GetPixel(x, y), restored.GetPixel(x, y), "Native rendering was not restored.");
            }
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
    }

    private static Bitmap Render(Control control)
    {
        var image = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(image, new Rectangle(Point.Empty, control.Size));
        return image;
    }

    // Allow for antialiasing on narrow glyphs.
    private static int Pixels(Bitmap image, Rectangle area, Color ink)
    {
        var count = 0;
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
            {
                var pixel = image.GetPixel(x, y);
                if (Math.Abs(pixel.R - ink.R) + Math.Abs(pixel.G - ink.G) + Math.Abs(pixel.B - ink.B) < 60) count++;
            }
        return count;
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DisabledListsKeepTheFieldBelowAndBesideRows(bool adapterList)
    {
        ListView list;
        if (adapterList)
        {
            var grid = new ReferenceAdapterList { View = View.Details, ShowGroups = false };
            grid.UseTmacAppearance(TmacDialog.RasterFont);
            grid.Columns.Add(new OLVColumn("Adapter", "Name") { Width = 100 });
            grid.SetObjects(new[] { new { Name = "Ethernet" } });
            list = grid;
        }
        else
        {
            list = new ListView { View = View.Details };
            list.Columns.Add("Adapter", 100);
            list.Items.Add("Ethernet");
        }
        list.Size = new Size(180, 90);
        list.Enabled = false;
        BothPalettes(list, () =>
        {
            list.Enabled = true;
            list.Enabled = false;
            using var image = Render(list);
            var row = list.GetItemRect(0);
            Assert.AreEqual(DesktopTheme.Field.ToArgb(), image.GetPixel(40, 76).ToArgb());
            Assert.AreEqual(DesktopTheme.Field.ToArgb(), image.GetPixel(145, row.Top + 8).ToArgb());
            Assert.IsFalse(list.Enabled);
        });
    }

    [STATestMethod]
    [DataRow("&Random MAC Address", 145)]
    [DataRow("&Change Now !", 105)]
    [DataRow("Restore &Original", 105)]
    public void CompactButtonsMatchTheWholeDisabledCaptionAndFollowKeyboardCues(string caption, int width)
    {
        var button = new Button { Text = caption, Size = new Size(width, 20), FlatStyle = FlatStyle.System };
        BothPalettes(button, () =>
        {
            int[] Rows(bool enabled)
            {
                button.Enabled = enabled;
                using var image = Render(button);
                var face = DesktopTheme.Raised.ToArgb();
                return Enumerable.Range(1, image.Height - 2).Where(y =>
                    Enumerable.Range(1, width - 2).Any(x => image.GetPixel(x, y).ToArgb() != face)).ToArray();
            }

            // The first enabled paint initializes WinForms' keyboard cues from the desktop.
            using var initial = Render(button);
            SendMessageW(button.Handle, 0x128 /* WM_UPDATEUISTATE */, (IntPtr)0x20002 /* show accelerators */, IntPtr.Zero);
            var complete = Rows(false);
            Assert.IsTrue(complete.Length >= 8);
            CollectionAssert.AreEqual(complete, Rows(true));
            using var shown = Render(button);
            SendMessageW(button.Handle, 0x128, (IntPtr)0x20001 /* hide accelerators */, IntPtr.Zero);
            using var hidden = Render(button);
            var area = Rectangle.Inflate(button.ClientRectangle, -1, -1);
            Assert.IsTrue(Pixels(shown, area, DesktopTheme.Text) > Pixels(hidden, area, DesktopTheme.Text));
            CollectionAssert.AreEqual(Rows(false), Rows(true));
        });
    }

    private sealed class CommandButton : Button
    {
        public override bool Focused => true;
        internal void Hover() => OnMouseEnter(EventArgs.Empty);
        internal void Press() => OnKeyDown(new KeyEventArgs(Keys.Space));
        internal void Release()
        {
            OnKeyUp(new KeyEventArgs(Keys.Space));
            OnMouseLeave(EventArgs.Empty);
        }
    }

    [STATestMethod]
    public void CompactButtonsRetainHoverPressedAndFocusFeedback()
    {
        var button = new CommandButton { Text = "&Change Now !", Size = new Size(105, 20) };
        BothPalettes(button, () =>
        {
            using var initial = Render(button);
            SendMessageW(button.Handle, 0x128, (IntPtr)0x10002 /* show focus */, IntPtr.Zero);
            using var focused = Render(button);
            Assert.IsTrue(Enumerable.Range(1, button.Width - 2).Any(x =>
                focused.GetPixel(x, 1).ToArgb() != DesktopTheme.Raised.ToArgb()));
            button.Hover();
            using var hover = Render(button);
            Assert.AreEqual(DesktopTheme.Hover.ToArgb(), hover.GetPixel(5, 5).ToArgb());
            button.Press();
            using var pressed = Render(button);
            Assert.AreNotEqual(hover.GetPixel(5, 5), pressed.GetPixel(5, 5));
            Assert.AreNotEqual(DesktopTheme.Raised.ToArgb(), pressed.GetPixel(5, 5).ToArgb());
            button.Release();
        });
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [STATestMethod]
    [DataRow(false, 13)]
    [DataRow(false, 22)]
    [DataRow(true, 22)]
    public void DisabledOptionsHaveAMutedOutlineAndMark(bool radio, int height)
    {
        ButtonBase option = radio ? new RadioButton() : new CheckBox();
        option.Size = new Size(140, height);
        option.Text = "Start with 02";
        option.Enabled = false;
        BothPalettes(option, () =>
        {
            void SetChecked(bool value)
            {
                if (option is CheckBox check) check.Checked = value;
                else ((RadioButton)option).Checked = value;
            }
            var box = new Rectangle(0, 0, 16, height);
            SetChecked(false);
            using var empty = Render(option);
            var outline = Pixels(empty, box, DesktopTheme.Muted);
            Assert.IsTrue(outline >= 20);
            SetChecked(true);
            using var marked = Render(option);
            Assert.IsTrue(Pixels(marked, box, DesktopTheme.Muted) > outline + 5);
            SetChecked(false);
        });
    }

    [STATestMethod]
    [DataRow(ComboBoxStyle.DropDownList)]
    [DataRow(ComboBoxStyle.DropDown)]
    public void DisabledCombosUseMutedTextAndKeepSelection(ComboBoxStyle style)
    {
        var combo = new ComboBox { DropDownStyle = style, Enabled = false };
        combo.Items.Add("Private");
        combo.SelectedIndex = 0;
        BothPalettes(combo, () =>
        {
            using var image = Render(combo);
            Assert.IsTrue(Pixels(image, new Rectangle(3, 3, 60, image.Height - 6), DesktopTheme.Muted) > 10);
            Assert.AreEqual("Private", combo.Text);
        });
    }

    [STATestMethod]
    public void DisabledLinksUseFlatMutedText()
    {
        var link = new LinkLabel { Text = "Use a private address on this network", Size = new Size(329, 16), Enabled = false };
        BothPalettes(link, () =>
        {
            using var image = Render(link);
            Assert.IsTrue(Pixels(image, link.ClientRectangle, DesktopTheme.Muted) > 40);
        });
    }
}
