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
            foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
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
        Assert.AreEqual("In the MAC boxes: " + Mac, entered.Controls.OfType<Label>().Single().Text);
        Assert.AreEqual("On the adapter: 00-AA-BB-CC-DD-EE", fallback.Controls.OfType<Label>().Single().Text);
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

    private HiddenMainForm CreateMainForm()
    {
        var path = Path.Combine(_folder, "test.set");
        new TmacSettings(false, false, false, false, false).Save(path);
        return new HiddenMainForm(path);
    }

    [STATestMethod]
    public void UsingASavedAddressClearsBothKindsOfVendorWithoutCommittingASelection()
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            var boxes = form.Controls.Find("macTextBox", true).Single();
            var vendor = (ComboBox)form.Controls.Find("VendorComboBox", true).Single();
            _ = vendor.Handle;
            var entry = new Vendor("FCB10D", "Previous vendor");
            vendor.Items.Add(entry);
            var commits = 0;
            vendor.SelectionChangeCommitted += (_, _) => commits++;

            foreach (var selected in new[] { true, false })
            {
                if (selected) vendor.SelectedIndex = 0;
                else vendor.Text = "Random vendor";
                boxes.Controls.OfType<TextBox>().First().Text = "AA";
                Assert.AreEqual(selected ? entry.ComboText : "Random vendor", vendor.Text);

                form.UseSavedAddress(Mac);
                Assert.AreEqual(Mac, boxes.Text);
                Assert.IsNull(vendor.SelectedItem);
                Assert.AreEqual(string.Empty, vendor.Text);
                Assert.AreEqual(0, commits);
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void MainAndTrayMenuMnemonicsAreUniqueWithinEachSubmenu()
    {
        static void Check(Menu parent)
        {
            var keys = new HashSet<char>();
            foreach (MenuItem item in parent.MenuItems)
            {
                var key = char.ToUpperInvariant(item.Mnemonic);
                if (key != '\0') Assert.IsTrue(keys.Add(key), $"Duplicate {key} in {item.Text}");
                Check(item);
            }
        }

        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            Check(form.Menu!);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            var area = typeof(MainForm).GetField("_notificationArea", fields)!.GetValue(form);
            var tray = (ContextMenu)typeof(NotificationArea).GetField("_menu", fields)!.GetValue(area)!;
            Check(tray);
            // The first command changes from Show Window to Hide Window when restored.
            Assert.IsFalse(tray.MenuItems.Cast<MenuItem>().Skip(1).Any(item => char.ToUpperInvariant(item.Mnemonic) == 'H'));
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    // Meaningful in both ordinary and high contrast colours. Run the suite with Windows high contrast on as well.
    [STATestMethod]
    public void LinksAddressesAndTrafficStayReadableInTheWindowsColours()
    {
        static double Luminance(Color color)
        {
            static double Channel(byte value)
            {
                var part = value / 255.0;
                return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }

        static void Readable(Color ink, Color paper, string what)
        {
            var (a, b) = (Luminance(ink), Luminance(paper));
            var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            Assert.IsTrue(ratio >= 3, $"{what}: contrast {ratio:0.0} between {ink} and {paper}");
        }

        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var previous = DesktopTheme.PreferDark;
        var windows = DesktopTheme.WindowsColorsAreDark;
        var failures = new List<string>();
        void Try(Action check)
        {
            try { check(); }
            catch (AssertFailedException ex) { failures.Add(ex.Message); }
        }

        try
        {
            // Use this computer's real colours, as the app does: dark ones without high contrast get the light palette.
            DesktopTheme.WindowsColorsAreDark = DesktopTheme.ReadWindowsColors;
            DesktopTheme.PreferDark = false;
            using var form = CreateMainForm();
            var why = (Label)typeof(MainForm).GetField("_whyLabel", fields)!.GetValue(form)!;
            Try(() => Readable(why.ForeColor, why.BackColor, "Why? link"));

            using var dialog = new Form();
            var address = new Dzmac.Controls.TmacIpAddressBox();
            dialog.Controls.Add(address);
            DesktopTheme.Apply(dialog);
            foreach (var box in address.Controls.OfType<TextBox>().Take(1))
                Try(() => Readable(box.ForeColor, box.BackColor, "IP address digits"));
            Try(() => Readable(address.ForeColor, address.BackColor, "IP address dots"));

            var traffic = (Control)typeof(MainForm).GetField("_trafficView", fields)!.GetValue(form)!;
            using var image = new Bitmap(traffic.Width, traffic.Height);
            traffic.DrawToBitmap(image, new Rectangle(Point.Empty, traffic.Size));
            if (SystemInformation.HighContrast)
                Try(() => Assert.AreEqual(SystemColors.Window.ToArgb(), image.GetPixel(3, 3).ToArgb(), "Traffic totals ignore the high contrast background"));
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            DesktopTheme.WindowsColorsAreDark = windows;
        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));
    }

    [STATestMethod]
    public void ThemeSwitchPreservesThePopulatedVendorHandle()
    {
        if (SystemInformation.HighContrast) return;
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            var combo = (ComboBox)form.Controls.Find("VendorComboBox", true).Single();
            var handle = combo.Handle;
            var vendors = new List<Vendor> { new Vendor("ABCDEF", "First"), new Vendor("001122", "Second") };
            MainForm.AppendVendorBatch(combo, vendors);
            combo.SelectedIndex = 1;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainForm).GetField("_vendorComboItems", flags)!.SetValue(form, vendors);
            typeof(MainForm).GetField("_isVendorListReady", flags)!.SetValue(form, true);
            var apply = typeof(MainForm).GetMethod("ApplyDesktopPalette", flags)!;
            foreach (var dark in new[] { false, true, false })
            {
                DesktopTheme.PreferDark = dark;
                apply.Invoke(form, null);
                Assert.AreEqual(handle, combo.Handle);
                Assert.AreEqual(1, combo.SelectedIndex);
                Assert.AreEqual(vendors[1].ComboText, combo.Text);
                CollectionAssert.AreEqual(vendors, combo.Items.Cast<Vendor>().ToList());
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void SpeedFitsFractionalRatesWithRulesAndScrollbars()
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            var grid = form.Controls.OfType<ReferenceAdapterList>().Single();
            _ = grid.Handle;
            grid.DataSource = new List<NetworkConnection>();
            var rates = new[] { "1 gbps", "866.67 mbps", "1234.56 tbps" };
            foreach (var rules in new[] { false, true })
            {
                MainForm.ShowRuleColumn(grid, rules);
                foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
                {
                    grid.ClientSize = new Size((int)(580 * scale), 97);
                    MainForm.SizeConnectionColumns(grid, scale, rates);
                    foreach (var rate in rates)
                        Assert.IsTrue(grid.Columns[4].Width >= TextRenderer.MeasureText(rate, grid.Font).Width + 12 * scale, rate);
                    Assert.IsTrue(grid.Columns.Cast<ColumnHeader>().Sum(c => c.Width) <= grid.ClientSize.Width);
                    MainForm.SizeConnectionColumns(grid, scale, new[] { "1 gbps" });
                    Assert.AreEqual((int)Math.Round(63 * scale), grid.Columns[4].Width);
                }
            }
            grid.DataSource = null;
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void RuleColumnFitsAtEveryScaleWithAndWithoutAScrollbar()
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            var grid = form.Controls.OfType<ReferenceAdapterList>().Single();
            _ = grid.Handle;
            grid.DataSource = new List<NetworkConnection>();
            int[] Widths() => grid.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
            foreach (var width in new[] { 597, 580 })
            {
                int Px(int pixels) => (int)Math.Round(pixels * scale);
                var context = $"scale={scale}, width={width}";
                grid.ClientSize = new Size(Px(width), Px(97));
                MainForm.SizeConnectionColumns(grid, scale);
                var classic = Widths();
                CollectionAssert.AreEqual(new[] { 200, 63, 117, 133, 63 }.Select(Px).ToArray(), classic, context);
                MainForm.ShowRuleColumn(grid, true);
                MainForm.SizeConnectionColumns(grid, scale);
                var visible = Widths();
                Assert.IsTrue(visible.Sum() <= grid.ClientSize.Width, context);
                Assert.IsTrue(visible[0] >= Px(130), context);
                Assert.IsTrue(visible[3] >= Px(84) && visible[3] < classic[3], context);
                Assert.IsTrue(visible[5] >= Px(114) && visible[5] < Px(128), context);
                foreach (var i in new[] { 1, 2, 4 }) Assert.AreEqual(classic[i], visible[i], context);
                using var font = new Font(grid.Font.FontFamily, grid.Font.Size * (float)scale, grid.Font.Style);
                foreach (ColumnHeader column in grid.Columns)
                    Assert.IsTrue(TextRenderer.MeasureText(column.Text, font).Width <= column.Width, context + " " + column.Text);
                MainForm.SizeConnectionColumns(grid, scale);
                CollectionAssert.AreEqual(visible, Widths(), context);
                MainForm.ShowRuleColumn(grid, false);
                MainForm.SizeConnectionColumns(grid, scale);
                CollectionAssert.AreEqual(classic, Widths(), context);
            }
            grid.DataSource = null;
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    [STATestMethod]
    public void MainControlsUseFreeSpaceAndTheOptionalColumnRestoresClassicWidths()
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            using var form = CreateMainForm();
            var saved = form.Controls.Find("SavedAddressesLink", true).Single();
            var verdict = form.Controls.Find("DriverVerdict", true).Single();
            Assert.AreEqual("Saved addresses", saved.AccessibleName);
            Assert.AreEqual("Driver support", verdict.AccessibleName);
            Assert.IsTrue(saved.TabStop);
            Assert.IsFalse(verdict.TabStop);
            Assert.IsTrue(form.Controls.Find("PersistentAddressCheckBox", true).Single().TabIndex < saved.TabIndex);
            Assert.IsTrue(saved.TabIndex < form.Controls.Find("ZeroTwoCheckBox", true).Single().TabIndex);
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
            Assert.IsTrue(visible[0] >= 130);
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
