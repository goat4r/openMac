using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.DTO;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class SurfaceLayoutTests : WinFormsTest
{
    private const string Mac = "02-11-22-33-44-55";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private SavedAddresses Store() => new SavedAddresses(Path.Combine(_folder, "addresses.json"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [STATestMethod]
    public void SavedDialogsFitAtEveryScaleInBothThemes()
    {
        var store = Store();
        store.Add("Console clone", Mac);
        var previous = DesktopTheme.PreferDark;
        try
        {
            foreach (var dark in new[] { false, true })
            foreach (var scale in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                DesktopTheme.PreferDark = dark;
                using var list = new SavedAddressesDialog(store, Mac, null);
                using var save = new SavedAddressNameDialog(Mac, null);
                using var rename = new SavedAddressNameDialog(Mac, new string('W', 40));
                CheckLayout(list, scale);
                CheckLayout(save, scale);
                CheckLayout(rename, scale);
                Assert.AreEqual(40, rename.Controls.OfType<TextBox>().Single().MaxLength);
                Assert.AreEqual(new string('W', 40), rename.EntryName);
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    private static void CheckLayout(Form form, float scale)
    {
        _ = form.Handle;
        foreach (Control control in form.Controls) _ = control.Handle;
        TmacDialog.Style(form);
        DesktopTheme.Apply(form);
        form.Scale(new SizeF(scale, scale));
        using var font = new Font(form.Font.FontFamily, form.Font.Size * scale, form.Font.Style);
        form.Font = font;
        form.PerformLayout();
        var controls = form.Controls.Cast<Control>().ToArray();
        foreach (var control in controls)
        {
            var message = $"{scale} {form.Text}, {control.Text} {control.Bounds}";
            Assert.IsTrue(form.ClientRectangle.Contains(control.Bounds), message);
            foreach (var other in controls.Where(c => c != control))
                Assert.IsFalse(control.Bounds.IntersectsWith(other.Bounds), message + " overlaps " + other.Text);
            if (control is Label or Button)
            {
                var size = TextRenderer.MeasureText(control.Text.Replace("&", ""), font);
                Assert.IsTrue(size.Width <= control.ClientSize.Width && size.Height <= control.ClientSize.Height, message);
            }
            if (control is TextBox edit) Assert.IsTrue(edit.Height >= edit.PreferredHeight, message);
            if (control is ListView list)
            {
                Assert.IsTrue(list.Columns[0].Width + list.Columns[1].Width <= list.ClientSize.Width, message);
                Assert.IsTrue(TextRenderer.MeasureText(Mac, font).Width <= list.Columns[1].Width, message);
                Assert.IsTrue(list.ClientRectangle.Contains(list.Items[0].Bounds), message);
            }
        }
    }

    [STATestMethod]
    public void SavePreviewPrefersCompleteBoxesOnlyFallingBackToLiveWhenEmpty()
    {
        var store = Store();
        var live = new MacAddress("00AABBCCDDEE");
        using var noAddress = new SavedAddressesDialog(store, "-----", null);
        using var incomplete = new SavedAddressesDialog(store, "02-----", live);
        using var entered = new SavedAddressesDialog(store, Mac, live);
        using var fallback = new SavedAddressesDialog(store, "-----", live);
        Button Save(Form form) => form.Controls.OfType<Button>().Single(b => b.Text.Contains("Save"));
        Assert.IsFalse(Save(noAddress).Enabled);
        Assert.IsFalse(Save(incomplete).Enabled);
        Assert.IsTrue(Save(entered).Enabled);
        StringAssert.Contains(entered.Controls.OfType<Label>().Single().Text, Mac);
        StringAssert.Contains(fallback.Controls.OfType<Label>().Single().Text, "00-AA-BB-CC-DD-EE");
        Assert.IsTrue(fallback.Controls.OfType<Button>().Where(b => b.Text is "&Use" or "&Delete" or "&Rename...").All(b => !b.Enabled));
    }

    [STATestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(SavedAddresses.Limit)]
    public void SavedAddressesResizeAndDisposeWithNativeHandles(int count)
    {
        var store = Store();
        for (var i = 0; i < count; i++) store.Add("Entry " + i, Mac);
        using var dialog = new SavedAddressesDialog(store, Mac, null);
        var list = dialog.Controls.OfType<ListView>().Single();
        // A list created before its parent can lose its scrollbar after its columns are gone.
        _ = list.Handle;
        _ = dialog.Handle;
        dialog.PerformLayout();
        Assert.AreEqual(count, list.Items.Count);
        dialog.Width += 60;
        list.Width += 60;
        var width = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
        Assert.AreEqual(width * 2 / 3, list.Columns[0].Width);
        Assert.AreEqual(width / 3, list.Columns[1].Width);
    }

    [STATestMethod]
    public void SavedAddressResizeToleratesPartiallyRemovedColumns()
    {
        using var dialog = new SavedAddressesDialog(Store(), Mac, null);
        var list = dialog.Controls.OfType<ListView>().Single();
        _ = list.Handle;
        // Reproduce the teardown order even when Windows doesn't remove a scrollbar.
        list.Columns.RemoveAt(1);
        list.Width += 10;
        list.Columns.Clear();
        list.Width += 10;
    }

    [STATestMethod]
    public void FullListExplainsTheLimitBeforeAskingForAName()
    {
        var store = Store();
        for (var i = 0; i < SavedAddresses.Limit; i++) store.Add("Test " + i, Mac);
        using var dialog = new SavedAddressesDialog(store, Mac, null);
        _ = dialog.Controls.OfType<ListView>().Single().Handle;
        var buttons = dialog.Controls.OfType<Button>().ToArray();
        Assert.IsFalse(buttons.Single(b => b.Text.Contains("Save")).Enabled);
        Assert.IsTrue(buttons.Single(b => b.Text == "&Delete").Enabled);
        StringAssert.Contains(dialog.Controls.OfType<Label>().Single().Text, "Delete one");
    }

    [STATestMethod]
    public void ActivatingSavedRowReturnsOnlyTheSelectedAddress()
    {
        var store = Store();
        store.Add("One", Mac);
        store.Add("Two", "02AABBCCDDEE");
        using var dialog = new SavedAddressesDialog(store, "-----", null);
        var list = dialog.Controls.OfType<ListView>().Single();
        _ = list.Handle;
        list.Items[1].Selected = true;
        Assert.IsTrue(dialog.Controls.OfType<Button>().Single(b => b.Text == "&Use").Enabled);
        typeof(ListView).GetMethod("OnItemActivate", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(list, new object[] { EventArgs.Empty });
        Assert.AreEqual(DialogResult.OK, dialog.DialogResult);
        Assert.AreEqual("02-AA-BB-CC-DD-EE", dialog.SelectedAddress);
        Assert.AreEqual(2, store.Entries.Count);
    }

    private sealed class HiddenMainForm : MainForm
    {
        internal HiddenMainForm(string settings) : base(null, settings)
        {
            _ = Handle;
            _ = Controls.OfType<TabControl>().Single().Handle;
            OnLoad(EventArgs.Empty);
        }

        internal void SizeColumns() => OnResize(EventArgs.Empty);
    }

    [STATestMethod]
    public void MainControlsUseFreeSpaceAndTheOptionalColumnRestoresClassicWidths()
    {
        var path = Path.Combine(_folder, "test.set");
        new TmacSettings(false, false, false, false, false).Save(path);
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = new HiddenMainForm(path);
            foreach (var name in new[] { "SavedAddressesLink", "DriverVerdict" })
            {
                var added = form.Controls.Find(name, true).Single();
                Assert.IsTrue(added.Parent!.ClientRectangle.Contains(added.Bounds), name);
                foreach (Control other in added.Parent.Controls)
                    if (other != added && other.Name != "WikiLink")
                        Assert.IsFalse(added.Bounds.IntersectsWith(other.Bounds), name + " overlaps " + other.Name);
            }

            var grid = form.Controls.OfType<ReferenceAdapterList>().Single();
            _ = grid.Handle;
            grid.DataSource = new List<NetworkConnection>();
            form.SizeColumns();
            int[] Widths() => grid.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
            var classic = Widths();
            Assert.AreEqual(5, classic.Length);
            Assert.AreEqual(5, grid.AllColumns.Count);
            MainForm.ShowRuleColumn(grid, true);
            MainForm.ShowRuleColumn(grid, true);
            form.SizeColumns();
            var visible = Widths();
            Assert.AreEqual(6, visible.Length);
            Assert.AreEqual(6, grid.AllColumns.Count);
            foreach (var i in new[] { 1, 2, 4 }) Assert.AreEqual(classic[i], visible[i]);
            Assert.AreEqual("Rule / next change", grid.Columns[5].Text);
            Assert.IsTrue(visible.Sum() <= grid.ClientSize.Width);
            DesktopTheme.PreferDark = true;
            DesktopTheme.Apply(form);
            form.SizeColumns();
            CollectionAssert.AreEqual(visible, Widths());
            MainForm.ShowRuleColumn(grid, false);
            form.SizeColumns();
            CollectionAssert.AreEqual(classic, Widths());
            Assert.AreEqual(5, grid.AllColumns.Count);
            grid.DataSource = null;
        }
        finally { DesktopTheme.PreferDark = previous; }
    }
}
