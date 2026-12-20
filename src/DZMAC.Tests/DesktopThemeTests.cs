using System.Drawing;
using System.Windows.Forms;
using Dzmac.Cli.Commands;
using Dzmac.Core;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class DesktopThemeTests : WinFormsTest
{
    [TestMethod]
    public void SavedThemePreservesEarlierDesktopSwitchesAndLeavesLegacyFileAlone()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var path = Path.Combine(root.FullName, "test.set");
        try
        {
            Assert.IsFalse(DesktopPreferences.Read(path).DarkMode);
            File.WriteAllLines(path + ".options", new[] { "False", "True" });
            var old = DesktopPreferences.Read(path);
            Assert.IsFalse(old.DarkMode);
            Assert.IsFalse(old.AllAdapters);
            old.DarkMode = true;
            old.Save(path);
            var saved = DesktopPreferences.Read(path);
            Assert.IsTrue(saved.DarkMode);
            Assert.IsTrue(saved.CheckConnection);
            Assert.IsFalse(saved.AllAdapters);
            saved.DarkMode = false;
            saved.Save(path);
            Assert.IsFalse(DesktopPreferences.Read(path).DarkMode);
            File.WriteAllLines(path + ".options", new[] { "False", "False", "unknown" });
            var damaged = DesktopPreferences.Read(path);
            Assert.IsFalse(damaged.DarkMode);
            Assert.IsFalse(damaged.AllAdapters);
            Assert.IsFalse(damaged.CheckConnection);
            Assert.IsFalse(File.Exists(path));
        }
        finally
        {
            File.Delete(path + ".options");
            root.Delete();
        }
    }

    [TestMethod]
    public void ConsoleAcceptsThemePreviewsAndRejectsInvalidSwitches()
    {
        foreach (var value in new[] { "true", "false", "wrong" })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var code = CommandRouter.Run(new[] { "settings", "set", "dark-mode", value, "--dry-run", "--json" }, output, error);
            Assert.AreEqual(value == "wrong" ? 2 : 0, code, output + error.ToString());
            StringAssert.Contains(output.ToString(), "dark-mode");
        }
    }

    [STATestMethod]
    public void DisabledCommandsKeepReadableCaptionsInDarkMode()
    {
        if (SystemInformation.HighContrast) return;
        using var form = new Form();
        var button = new Button { Text = "Restore Original", Enabled = false, Size = new Size(105, 20) };
        form.Controls.Add(button);
        var previous = DesktopTheme.PreferDark;
        try
        {
            DesktopTheme.PreferDark = true;
            DesktopTheme.Apply(form);
            using var image = new Bitmap(button.Width, button.Height);
            button.DrawToBitmap(image, button.ClientRectangle);
            // Ignore the border. A native disabled caption was almost black on the dark button.
            var brightPixels = 0;
            for (int x = 3; x < image.Width - 3; x++)
                for (int y = 3; y < image.Height - 3; y++)
                    if (image.GetPixel(x, y).GetBrightness() > 0.55f) brightPixels++;
            Assert.IsTrue(brightPixels > 20, "The disabled caption has too little contrast.");
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void ThemeSwitchRestoresNativeControlsWithoutLosingInput()
    {
        using var form = new Form();
        var panel = new GroupBox { FlatStyle = FlatStyle.System };
        var edit = new TextBox { Text = "Test input" };
        var link = new LinkLabel { Text = "Link", LinkColor = Color.Blue };
        var button = new Button { Text = "Test", FlatStyle = FlatStyle.System };
        var list = new ListView { GridLines = true, View = View.Details };
        list.Columns.Add("Adapter");
        list.Items.Add("Ethernet");
        form.Controls.Add(panel);
        panel.Controls.AddRange(new Control[] { edit, link, button, list });
        var original = form.BackColor;
        var originalButton = button.BackColor;
        var previous = DesktopTheme.PreferDark;
        try
        {
            _ = list.Handle;
            for (var count = 0; count < 2; count++)
            {
                DesktopTheme.PreferDark = true;
                DesktopTheme.Apply(form);
                DesktopTheme.Apply(form);
                if (!SystemInformation.HighContrast)
                {
                    Assert.AreEqual(DesktopTheme.Field, edit.BackColor);
                    Assert.AreEqual(DesktopTheme.Surface, form.BackColor);
                    Assert.AreEqual(DesktopTheme.Accent, link.LinkColor);
                    Assert.AreEqual(FlatStyle.Flat, button.FlatStyle);
                    Assert.IsTrue(edit.ForeColor.GetBrightness() > edit.BackColor.GetBrightness() + 0.5f);
                    Assert.IsFalse(list.GridLines);
                }
                DesktopTheme.PreferDark = false;
                DesktopTheme.Apply(form);
                Assert.AreEqual(original, form.BackColor);
                Assert.AreEqual(Color.Blue, link.LinkColor);
                Assert.AreEqual(FlatStyle.System, button.FlatStyle);
                Assert.AreEqual(originalButton, button.BackColor);
                Assert.AreEqual(FlatStyle.System, panel.FlatStyle);
                Assert.IsTrue(list.GridLines);
                Assert.AreEqual("Test input", edit.Text);
                Assert.AreEqual("Ethernet", list.Items[0].Text);
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }
}
