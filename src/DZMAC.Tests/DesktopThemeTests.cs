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

    [STATestMethod]
    public void LightModeStaysLightWhenWindowsColorsAreDark()
    {
        if (SystemInformation.HighContrast) return;
        using var form = new Form();
        var edit = new TextBox { Text = "Test input" };
        var link = new LinkLabel { Text = "Link", LinkColor = Color.Blue };
        var button = new Button { Text = "Test", FlatStyle = FlatStyle.System };
        var list = new ListView { GridLines = true, View = View.Details };
        list.Columns.Add("Adapter");
        form.Controls.AddRange(new Control[] { edit, link, button, list });
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        try
        {
            void Expect(Color surface, Color field, bool light)
            {
                DesktopTheme.Apply(form);
                Assert.AreEqual(surface.ToArgb(), form.BackColor.ToArgb());
                Assert.AreEqual(field.ToArgb(), edit.BackColor.ToArgb());
                Assert.AreEqual(field.ToArgb(), list.BackColor.ToArgb());
                var contrast = edit.BackColor.GetBrightness() - edit.ForeColor.GetBrightness();
                Assert.IsTrue(light ? contrast > 0.5f : contrast < -0.5f);
                Assert.IsTrue(Math.Abs(link.LinkColor.GetBrightness() - form.BackColor.GetBrightness()) > 0.4f);
                Assert.AreEqual(FlatStyle.Flat, button.FlatStyle);
            }

            _ = list.Handle;
            DesktopTheme.WindowsColorsAreDark = () => true;
            for (var count = 0; count < 2; count++)
            {
                DesktopTheme.PreferDark = false;
                Assert.IsTrue(DesktopTheme.IsLightPalette);
                Expect(Color.FromArgb(240, 240, 240), Color.White, light: true);
                DesktopTheme.PreferDark = true;
                Assert.IsFalse(DesktopTheme.IsLightPalette);
                Expect(Color.FromArgb(35, 41, 50), Color.FromArgb(23, 29, 37), light: false);
            }

            // Back to ordinary Windows colours: every control is native again.
            DesktopTheme.PreferDark = false;
            DesktopTheme.WindowsColorsAreDark = () => false;
            DesktopTheme.Apply(form);
            Assert.IsFalse(DesktopTheme.IsStyled);
            Assert.AreEqual(SystemColors.Control, form.BackColor);
            Assert.AreEqual(SystemColors.Window, edit.BackColor);
            Assert.AreEqual(Color.Blue, link.LinkColor);
            Assert.AreEqual(FlatStyle.System, button.FlatStyle);
            Assert.IsTrue(list.GridLines);
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }
    }

    [STATestMethod]
    public void MenuIsDrawnOnlyWhileAPaletteIsInUse()
    {
        if (SystemInformation.HighContrast) return;
        var save = new MenuItem("&Save") { Shortcut = Shortcut.CtrlS, Checked = true };
        var file = new MenuItem("&File", new[] { save, new MenuItem("-") });
        using var menu = new MainMenu(new[] { file });
        using var form = new Form { Menu = menu };
        var themed = new ThemedMenu(menu);
        var previous = DesktopTheme.PreferDark;
        try
        {
            foreach (var dark in new[] { false, true, false })
            {
                DesktopTheme.PreferDark = dark;
                themed.Apply(form);
                Assert.AreEqual(dark, file.OwnerDraw);
                Assert.AreEqual(dark, save.OwnerDraw);
            }

            Assert.AreEqual(string.Empty, ThemedMenu.ShortcutText(file));
            StringAssert.EndsWith(ThemedMenu.ShortcutText(save), "+S");

            DesktopTheme.PreferDark = true;
            using var image = new Bitmap(200, 24);
            using (var g = Graphics.FromImage(image))
                ThemedMenu.Paint(g, new Rectangle(0, 0, 200, 24), save, DrawItemState.None, bar: false);
            Assert.AreEqual(DesktopTheme.Surface.ToArgb(), image.GetPixel(198, 1).ToArgb());
            var bright = 0;
            for (var x = 0; x < image.Width; x++)
                for (var y = 0; y < image.Height; y++)
                    if (image.GetPixel(x, y).GetBrightness() > 0.6f) bright++;
            Assert.IsTrue(bright > 30, "The menu caption has too little contrast.");
        }
        finally { DesktopTheme.PreferDark = previous; }
    }
}
