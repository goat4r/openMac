using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Dzmac.Controls;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class DesktopFlowTests : WinFormsTest
{
    [STATestMethod]
    public void NativeShortcutsReachOnlyTheirEnabledActionFromAnAddressBox()
    {
        using var form = new Form();
        var action = new MenuItem("&Action");
        form.Menu = new MainMenu(new[] { action });
        var edit = new MacTextBox();
        var random = new Button();
        var restore = new Button();
        form.Controls.AddRange(new Control[] { edit, random, restore });
        int draws = 0, restores = 0;
        var busy = false;
        action.MenuItems.Add(new MenuItem("Refresh") { Shortcut = Shortcut.F5 });
        MainForm.AddMacShortcuts(action, edit, random, (_, _) => draws++, restore, (_, _) => restores++, () => busy);
        var items = action.MenuItems.Cast<MenuItem>().Where(i => i.Shortcut != Shortcut.None).ToArray();
        CollectionAssert.AreEqual(new[] { Shortcut.F5, Shortcut.CtrlR, Shortcut.CtrlShiftR }, items.Select(i => i.Shortcut).ToArray());
        Assert.IsTrue(items.All(i => i.ShowShortcut));

        _ = form.Handle;
        var box = edit.Controls.OfType<TextBox>().First();
        var process = typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Send(Keys keys) => process.Invoke(box, new object[] { Message.Create(box.Handle, 0x0100, (IntPtr)Keys.R, IntPtr.Zero), keys });
        void Both()
        {
            Send(Keys.Control | Keys.R);
            Send(Keys.Control | Keys.Shift | Keys.R);
        }

        Both();
        Assert.AreEqual((1, 1), (draws, restores));
        busy = true;
        Both();
        Assert.AreEqual((1, 1), (draws, restores));
        busy = false;
        random.Enabled = false;
        Both();
        Assert.AreEqual((1, 2), (draws, restores));
        random.Enabled = true;
        restore.Enabled = false;
        Both();
        Assert.AreEqual((2, 2), (draws, restores));
        restore.Enabled = true;
        Both();
        Assert.AreEqual((3, 3), (draws, restores));

        var keyPress = typeof(Control).GetMethod("OnKeyPress", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var input in edit.Controls.OfType<TextBox>())
        {
            Assert.IsTrue(input.ShortcutsEnabled);
            foreach (var character in new[] { '\x03', '\x16', 'Q' })
            {
                var args = new KeyPressEventArgs(character);
                keyPress.Invoke(input, new object[] { args });
                Assert.AreEqual(character == 'Q', args.Handled, input.Name);
            }
        }
    }

    [STATestMethod]
    public void WifiDialogShowsTheExactTargetAndDefaultsToCloseAtEveryScale()
    {
        var retry = WifiRetryPlan.Create(new MacOperationResult
        {
            Code = MacResultCodes.NotApplied, Requested = new MacAddress("A8BBCCDDEEFF"), RefusalKind = AdapterKind.WiFi
        })!;
        AtEachScale(() => new WifiRefusedDialog(retry, "AA-00-11-22-33-44"), form =>
        {
            var button = form.Controls.OfType<Button>().Single(b => b.DialogResult == DialogResult.Retry);
            StringAssert.Contains(button.Text, "02-BB-CC-DD-EE-FF");
            StringAssert.Contains(form.Controls.OfType<Label>().Single().Text, "A8-BB-CC-DD-EE-FF");
            Assert.AreEqual(DialogResult.Cancel, form.CancelButton!.DialogResult);
            Assert.AreSame(form.CancelButton, form.AcceptButton);
        });
    }

    [STATestMethod]
    public void PresetDialogHighlightsOnlyChangesAndFitsAtEveryScale()
    {
        var preview = new PresetPreview(new[]
        {
            new PresetPreviewRow("Random MAC address", "AC-11-22-33-44-55", "02-11-22-33-44-55 (override)"),
            new PresetPreviewRow("Subnet mask", "255.255.255.0", "255.255.255.0"),
            new PresetPreviewRow("IPv6 addresses", "2001:db8::1/64", "2001:db8::1/64\r\n2001:db8:1234:5678:9abc:def0:1234:5678/112")
        });
        AtEachScale(() => new PresetPreviewDialog("Home & office", "Wireless", preview), form =>
        {
            Assert.AreEqual("What will change", form.Text);
            var table = form.Controls.OfType<DataGridView>().Single();
            _ = table.Handle;
            table.PerformLayout();
            Assert.IsTrue(table.ReadOnly);
            Assert.AreEqual(preview.Rows.Count, table.Rows.Count);
            CollectionAssert.AreEqual(new[] { "Setting", "Now", "After" }, table.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText).ToArray());
            for (int index = 0; index < preview.Rows.Count; index++)
            {
                var data = preview.Rows[index];
                var row = table.Rows[index];
                Assert.AreEqual(data.Changed ? DesktopTheme.Selection : DesktopTheme.Field, row.DefaultCellStyle.BackColor);
                CollectionAssert.AreEqual(new[] { data.Setting, data.Now, data.After }, row.Cells.Cast<DataGridViewCell>().Select(c => (string)c.Value).ToArray());
                Assert.IsTrue(row.Height >= row.GetPreferredHeight(index, DataGridViewAutoSizeRowMode.AllCells, true), data.Setting);
            }
            Assert.AreEqual(DialogResult.OK, form.AcceptButton!.DialogResult);
            Assert.AreEqual(DialogResult.Cancel, form.CancelButton!.DialogResult);
            Assert.IsTrue(((Button)form.AcceptButton).Enabled);
        });
    }

    [STATestMethod]
    public void PreviewKeepsActionsVisibleWhenTheScreenLimitsTheScaledSize()
    {
        using var form = new PresetPreviewDialog("Office", "Ethernet", new PresetPreview(Array.Empty<PresetPreviewRow>()));
        form.AutoScaleMode = AutoScaleMode.None;
        form.MaximumSize = new Size(1280, 760);
        form.Scale(new SizeF(2, 2));
        _ = form.Handle;
        form.PerformLayout();
        foreach (Control control in form.Controls)
            Assert.IsTrue(form.ClientRectangle.Contains(control.Bounds), control.Bounds.ToString());
        var grid = form.Controls.OfType<DataGridView>().Single();
        Assert.IsTrue(grid.Bottom < ((Button)form.AcceptButton!).Top);
        Assert.IsTrue(grid.Bottom < ((Button)form.CancelButton!).Top);
    }

    [STATestMethod]
    public void NoChangeDialogDisablesApplyAndCanBeCancelled()
    {
        using var form = new PresetPreviewDialog("Empty", "Ethernet", new PresetPreview(Array.Empty<PresetPreviewRow>()));
        StringAssert.Contains(form.Controls.OfType<Label>().Single().Text, "Nothing will change.");
        Assert.IsFalse(((Button)form.AcceptButton!).Enabled);
        Assert.AreEqual(DialogResult.None, form.DialogResult);
        Assert.AreEqual(DialogResult.Cancel, form.CancelButton!.DialogResult);
    }

    private static void AtEachScale(Func<Form> create, Action<Form> inspect)
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            foreach (var dark in new[] { false, true })
            foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                DesktopTheme.PreferDark = dark;
                using var form = create();
                DesktopTheme.Apply(form);
                form.AutoScaleMode = AutoScaleMode.None;
                using var font = new Font(form.Font.FontFamily, form.Font.Size * scale, form.Font.Style);
                form.Scale(new SizeF(scale, scale));
                form.Font = font;
                _ = form.Handle;
                form.PerformLayout();
                if (DesktopTheme.IsDark) Assert.AreEqual(DesktopTheme.Surface, form.BackColor);
                var controls = form.Controls.Cast<Control>().ToArray();
                foreach (var control in controls)
                {
                    var context = $"{form.Text} at {scale:P0} - {control.Text} {control.Bounds} in {form.ClientRectangle}";
                    Assert.IsTrue(form.ClientRectangle.Contains(control.Bounds), context);
                    foreach (var other in controls.Where(c => c != control))
                        Assert.IsFalse(control.Bounds.IntersectsWith(other.Bounds), context + " overlaps " + other.Bounds);
                    if (control is Label or Button)
                    {
                        var flags = control is Button ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
                        var size = TextRenderer.MeasureText(control.Text, control.Font, new Size(control.Width, int.MaxValue), flags);
                        Assert.IsTrue(size.Width <= control.Width && size.Height <= control.Height, context + " needs " + size);
                    }
                }
                inspect(form);
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }
}
