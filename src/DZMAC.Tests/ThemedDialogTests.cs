using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ThemedDialogTests : WinFormsTest
{
    [STATestMethod]
    public void OnlyStyledUiThreadsUseTheDialog()
    {
        using var owner = new Form();
        _ = owner.Handle;
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        using var context = new ApplicationContext();
        try
        {
            DesktopTheme.PreferDark = true;
            Assert.IsFalse(AppMessageBox.UseDialog(null));
            var results = new List<bool>();
            owner.BeginInvoke(new Action(() =>
            {
                try
                {
                    DesktopTheme.PreferDark = false;
                    results.Add(AppMessageBox.UseDialog(owner));
                    DesktopTheme.PreferDark = true;
                    results.Add(AppMessageBox.UseDialog(owner));
                    DesktopTheme.PreferDark = false;
                    DesktopTheme.WindowsColorsAreDark = () => true;
                    results.Add(AppMessageBox.UseDialog(null));
                    results.Add(Task.Run(() => AppMessageBox.UseDialog(owner)).GetAwaiter().GetResult());
                }
                finally { context.ExitThread(); }
            }));
            Application.Run(context);
            var styled = !SystemInformation.HighContrast;
            CollectionAssert.AreEqual(new[] { false, styled, styled, false }, results);
        }
        finally
        {
            DesktopTheme.WindowsColorsAreDark = windows;
            DesktopTheme.PreferDark = previous;
        }
    }

    [STATestMethod]
    [DataRow(MessageBoxButtons.OK, MessageBoxDefaultButton.Button1, DialogResult.OK, DialogResult.OK)]
    [DataRow(MessageBoxButtons.OKCancel, MessageBoxDefaultButton.Button2, DialogResult.Cancel, DialogResult.Cancel)]
    [DataRow(MessageBoxButtons.YesNo, MessageBoxDefaultButton.Button2, DialogResult.No, DialogResult.None)]
    [DataRow(MessageBoxButtons.YesNoCancel, MessageBoxDefaultButton.Button1, DialogResult.Yes, DialogResult.Cancel)]
    [DataRow(MessageBoxButtons.YesNoCancel, MessageBoxDefaultButton.Button3, DialogResult.Cancel, DialogResult.Cancel)]
    public void DefaultEscapeAndCloseMatchWindows(MessageBoxButtons buttons, MessageBoxDefaultButton initial,
        DialogResult enter, DialogResult escape)
    {
        using var font = SystemFonts.MessageBoxFont;
        using var box = new AppMessageBox("A & B?", "Question", buttons, MessageBoxIcon.Question,
            initial, font, new Size(1024, 768));
        var expected = buttons switch
        {
            MessageBoxButtons.OK => "OK",
            MessageBoxButtons.OKCancel => "OK Cancel",
            MessageBoxButtons.YesNo => "Yes No",
            _ => "Yes No Cancel"
        };
        var choices = box.Controls.OfType<Button>().ToArray();
        Assert.AreEqual(expected, string.Join(" ", choices.Select(b => b.DialogResult)));
        Assert.AreEqual(enter, box.AcceptButton!.DialogResult);
        Assert.AreSame((Button)box.AcceptButton, box.ActiveControl);
        Assert.AreEqual(escape, box.CancelButton?.DialogResult ?? DialogResult.None);
        Assert.AreEqual(AccessibleRole.Alert, box.AccessibleRole);
        Assert.AreEqual("A & B?", box.AccessibleDescription);
        StringAssert.Contains(box.CopyText(), "Question");
        StringAssert.Contains(box.CopyText(), "A & B?");
        foreach (var button in choices) StringAssert.Contains(box.CopyText(), button.Text.Replace("&", ""));
        Assert.AreEqual(escape == DialogResult.None, (GetClassLongW(box.Handle, -26) & 0x200 /* CS_NOCLOSE */) != 0);
        SendMessageW(box.Handle, 0x10 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        Assert.AreEqual(escape, box.DialogResult);
    }

    [STATestMethod]
    public void EnterEscapeAndMnemonicsUseTheActualButtons()
    {
        using var font = SystemFonts.MessageBoxFont;
        DialogResult Press(MessageBoxButtons buttons, Keys key)
        {
            using var box = new AppMessageBox("Proceed?", "Question", buttons, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2, font, new Size(1024, 768)) { Opacity = 0 };
            box.Shown += (_, _) =>
            {
                try
                {
                    var target = box.ActiveControl!;
                    var message = Message.Create(target.Handle, 0x100 /* WM_KEYDOWN */, (IntPtr)key, IntPtr.Zero);
                    if (key == Keys.Menu)
                    {
                        var label = box.Controls.OfType<Button>().First().Text;
                        var mnemonic = label.IndexOf('&');
                        if (mnemonic < 0) return;
                        message = Message.Create(target.Handle, 0x106 /* WM_SYSCHAR */, (IntPtr)label[mnemonic + 1], IntPtr.Zero);
                    }
                    target.PreProcessMessage(ref message);
                }
                finally
                {
                    if (box.DialogResult == DialogResult.None) box.DialogResult = DialogResult.Abort;
                }
            };
            return box.ShowDialog();
        }

        var previous = DesktopTheme.PreferDark;
        try
        {
            DesktopTheme.PreferDark = true;
            Assert.AreEqual(DialogResult.No, Press(MessageBoxButtons.YesNo, Keys.Enter));
            Assert.AreEqual(DialogResult.Yes, Press(MessageBoxButtons.YesNo, Keys.Menu));
            Assert.AreEqual(DialogResult.Abort, Press(MessageBoxButtons.YesNo, Keys.Escape));
            Assert.AreEqual(DialogResult.OK, Press(MessageBoxButtons.OK, Keys.Escape));
            Assert.AreEqual(DialogResult.Cancel, Press(MessageBoxButtons.YesNoCancel, Keys.Escape));
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void WrappedAndScrollableMessagesFitAtEachFontScale()
    {
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        try
        {
            DesktopTheme.WindowsColorsAreDark = () => true;
            var work = new Size(1024, 768);
            foreach (var dark in new[] { false, true })
            foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                DesktopTheme.PreferDark = dark;
                using var font = new Font("Segoe UI", 9 * scale);
                var paragraph = "There is a problem with the Windows settings for this connection.\r\n\r\n" +
                    "Do you want to keep the settings for Wireless & Ethernet and try again?";
                using var box = new AppMessageBox(paragraph, "Network status", MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2, font, work);
                _ = box.Handle;
                var label = box.Controls.OfType<Label>().Single();
                Assert.AreEqual(paragraph, label.Text);
                Assert.IsFalse(label.UseMnemonic);
                Assert.IsTrue(box.Width <= work.Width && box.Height <= work.Height);
                foreach (Control control in box.Controls)
                {
                    var flags = control is Button ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
                    var size = TextRenderer.MeasureText(control.Text, font, new Size(control.Width, int.MaxValue), flags);
                    var context = $"{scale} {control.Text} needs {size} in {control.Bounds}";
                    Assert.IsTrue(size.Width <= control.Width && size.Height <= control.Height, context);
                    Assert.IsTrue(box.ClientRectangle.Contains(control.Bounds), context);
                    foreach (Control other in box.Controls)
                        if (other != control) Assert.IsFalse(control.Bounds.IntersectsWith(other.Bounds), context);
                }

                var text = string.Join("\r\n", Enumerable.Repeat(paragraph, 40)) + new string('x', 800);
                using var longBox = new AppMessageBox(text, "OpenMAC", MessageBoxButtons.OK, MessageBoxIcon.None,
                    MessageBoxDefaultButton.Button1, font, work);
                var edit = longBox.Controls.OfType<TextBox>().Single();
                Assert.IsTrue(edit.WordWrap && edit.ReadOnly && edit.Multiline && edit.TabStop);
                Assert.AreEqual(ScrollBars.Vertical, edit.ScrollBars);
                Assert.AreEqual(text, edit.Text);
                Assert.IsTrue(longBox.Width <= work.Width && longBox.Height <= work.Height);
                Assert.IsTrue(edit.Bottom < ((Button)longBox.AcceptButton!).Top);
                StringAssert.Contains(longBox.CopyText(), text);
            }

            var unbroken = new string('W', 65000);
            using var messageFont = SystemFonts.MessageBoxFont;
            using var oversized = new AppMessageBox(unbroken, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error,
                MessageBoxDefaultButton.Button1, messageFont, work);
            var body = oversized.Controls.OfType<TextBox>().Single();
            _ = body.Handle;
            Assert.AreEqual(unbroken.Length, body.TextLength);
            Assert.IsTrue(body.GetLineFromCharIndex(body.TextLength - 1) > 100);
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetClassLongW(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
