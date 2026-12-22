using System.Reflection;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.DTO;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class RandomStyleTests : WinFormsTest
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_folder, "test.set");
    private readonly bool _dark = DesktopTheme.PreferDark;
    private readonly Func<string, MacAddress?>? _reader = PermanentAddressReader.Override;

    [TestCleanup]
    public void Cleanup()
    {
        DesktopTheme.PreferDark = _dark;
        PermanentAddressReader.Override = _reader;
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [TestMethod]
    public void MissingOldAndInvalidStylesKeepTheOtherPreferences()
    {
        Directory.CreateDirectory(_folder);
        Assert.AreEqual("vendor", DesktopPreferences.Read(SettingsPath).RandomStyle);
        foreach (var suffix in new[] { "", "\r\nTrue", "\r\nTrue\r\nOff", "\r\nTrue\r\nOff\r\ninvalid",
            "\r\nTrue\r\nOff\r\nbrand:", "\r\nTrue\r\nOff\r\nbrand:unlisted" })
        {
            File.WriteAllText(SettingsPath + ".options", "False\r\nFalse" + suffix);
            var prefs = DesktopPreferences.Read(SettingsPath);
            Assert.AreEqual("vendor", prefs.RandomStyle);
            Assert.IsFalse(prefs.AllAdapters);
            Assert.IsFalse(prefs.CheckConnection);
            Assert.AreEqual(suffix.Length > 0, prefs.DarkMode);
            Assert.AreEqual(suffix.Contains("Off") ? NotificationLevel.Off : NotificationLevel.ErrorsOnly, prefs.Notifications);
        }
    }

    [TestMethod]
    public void StyleSurvivesChangingADesktopSwitchAndLeavesLegacySettingsAlone()
    {
        foreach (var style in new[] { "vendor", "keep-vendor", "laa", "brand:tp-link" })
        {
            new DesktopPreferences { RandomStyle = style, Notifications = NotificationLevel.All, DarkMode = true }.Save(SettingsPath);
            var prefs = DesktopPreferences.Read(SettingsPath);
            prefs.CheckConnection = false;
            prefs.Save(SettingsPath);
            var saved = DesktopPreferences.Read(SettingsPath);
            Assert.AreEqual(style, saved.RandomStyle);
            Assert.IsTrue(saved.AllAdapters);
            Assert.IsFalse(saved.CheckConnection);
            Assert.IsTrue(saved.DarkMode);
            Assert.AreEqual(NotificationLevel.All, saved.Notifications);
            Assert.IsFalse(File.Exists(SettingsPath));
        }
    }

    private MainForm CreateForm()
    {
        new TmacSettings(false, false, false, false, false).Save(SettingsPath);
        return new MainForm(null, SettingsPath);
    }

    private static string Label(MenuItem item) => item.Text.Replace("&", "");

    private static MenuItem RandomCommand(MainForm form)
    {
        var action = form.Menu!.MenuItems.Cast<MenuItem>().Single(i => Label(i) == "Action");
        return action.MenuItems.Cast<MenuItem>().Single(i => i.Shortcut == Shortcut.CtrlR);
    }

    private static MenuItem[] Choices(MainForm form)
    {
        var random = RandomCommand(form);
        var styles = random.Parent!.MenuItems[random.Index + 1];
        Assert.AreEqual("Random address style", Label(styles));
        return styles.MenuItems.Cast<MenuItem>().ToArray();
    }

    [STATestMethod]
    public void StyleMenuOffersEveryBrandAndRemembersOneChoiceAcrossOtherMenuSaves()
    {
        new DesktopPreferences { AllAdapters = false, Notifications = NotificationLevel.All }.Save(SettingsPath);
        using (var form = CreateForm())
        {
            var items = Choices(form);
            Assert.IsTrue(items.All(i => i.RadioCheck));
            Assert.AreEqual("Any vendor", Label(items.Single(i => i.Checked)));
            var labels = new[] { "Any vendor", "Same vendor as this adapter", "Private address" }
                .Concat(MacGenerator.Brands.Keys.Select(key => AutomationEditor.Style("brand:" + key)));
            CollectionAssert.AreEquivalent(labels.ToArray(), items.Select(Label).ToArray());
            items.Single(i => Label(i) == "Brand - HP").PerformClick();
            Assert.AreEqual("Brand - HP", Label(items.Single(i => i.Checked)));
            var tools = form.Menu!.MenuItems.Cast<MenuItem>().Single(i => Label(i) == "Tools");
            tools.MenuItems.Cast<MenuItem>().Single(i => Label(i) == "Check connection after change").PerformClick();
        }
        var saved = DesktopPreferences.Read(SettingsPath);
        Assert.AreEqual("brand:hp", saved.RandomStyle);
        Assert.IsFalse(saved.AllAdapters);
        Assert.IsFalse(saved.CheckConnection);
        Assert.AreEqual(NotificationLevel.All, saved.Notifications);
        using var reopened = CreateForm();
        Assert.AreEqual("Brand - HP", Label(Choices(reopened).Single(i => i.Checked)));
    }

    private sealed class TestInterface : KernelDebugNetworkInterface
    {
        internal TestInterface() : base(Guid.NewGuid(), "Test", "Test", "", "",
            new InterfaceRow { AdminStatus = 1, AddressLength = 6, AddressLow = 0x33221102, AddressHigh = 0x5544 },
            false, true) { }
    }

    private sealed class Prompt : IUserPrompt
    {
        internal string? Message { get; private set; }
        public DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
        {
            Message = text;
            return DialogResult.OK;
        }
    }

    [STATestMethod]
    public void ButtonMenuAndCtrlRUseTheSelectedStyle()
    {
        using var form = CreateForm();
        using var row = new NetworkConnection(new NetworkAdapter(new TestInterface()), new AdapterAdminService());
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(MainForm).GetField("_selected", flags)!.SetValue(form, row);
        PermanentAddressReader.Override = _ => new MacAddress("C0D1E2334455");
        Choices(form).Single(i => Label(i) == "Same vendor as this adapter").PerformClick();
        var button = (Button)form.Controls.Find("RandomMacButton", true).Single();
        var address = form.Controls.Find("macTextBox", true).Single();
        _ = form.Handle;
        var box = address.Controls.OfType<TextBox>().First();

        void Check(Action draw)
        {
            address.Text = "";
            button.Enabled = true;
            draw();
            StringAssert.StartsWith(address.Text, "C0-D1-E2-");
        }
        // PerformClick skips buttons in a hidden window.
        Check(() => typeof(Button).GetMethod("OnClick", flags)!.Invoke(button, new object[] { EventArgs.Empty }));
        Check(RandomCommand(form).PerformClick);
        Check(() => typeof(Control).GetMethod("ProcessCmdKey", flags)!.Invoke(box,
            new object[] { Message.Create(box.Handle, 0x0100, (IntPtr)Keys.R, IntPtr.Zero), Keys.Control | Keys.R }));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EachStyleFillsTheBoxesAndShowsTheDrawnVendorUnlessPrivate(bool use02)
    {
        using var form = CreateForm();
        using var row = new NetworkConnection(new NetworkAdapter(new TestInterface()), new AdapterAdminService());
        using var vendors = new VendorList(Path.Combine(_folder, "vendors.csv"));
        var prompt = new Prompt();
        var any = new Vendor("A0B1C2", "Example", "Office");
        vendors.ReplaceAll(new[] { any });
        var address = form.Controls.Find("macTextBox", true).Single();
        var combo = (ComboBox)form.Controls.Find("VendorComboBox", true).Single();
        _ = combo.Handle;
        var check = (CheckBox)form.Controls.Find("ZeroTwoCheckBox", true).Single();
        check.Checked = use02;
        var choices = Choices(form);
        void Draw(Vendor expected)
        {
            form.FillRandomAddress(row, vendors, prompt);
            Assert.IsNull(prompt.Message, prompt.Message);
            var mac = new MacAddress(address.Text).ToString();
            StringAssert.StartsWith(mac, use02 ? "02" + expected.Oui.Substring(2) : expected.Oui);
            Assert.AreEqual(expected.ComboText, combo.Text);
            Assert.IsTrue(form.Controls.Find("ChangeMacButton", true).Single().Enabled);
        }
        Draw(any);
        var factory = new Vendor("C0D1E2", "Factory");
        vendors.AddRange(new[] { factory });
        PermanentAddressReader.Override = id => id == row.ConfigId ? new MacAddress("C0D1E2334455") : null;
        choices.Single(i => Label(i) == "Same vendor as this adapter").PerformClick();
        Draw(factory);
        var brands = MacGenerator.Brands.Select((brand, i) => new
        {
            Label = AutomationEditor.Style("brand:" + brand.Key), Vendor = new Vendor($"D0{i:X4}", brand.Value[0])
        }).ToArray();
        vendors.AddRange(brands.Select(b => b.Vendor));
        foreach (var brand in brands)
        {
            choices.Single(i => Label(i) == brand.Label).PerformClick();
            Draw(brand.Vendor);
        }
        combo.Items.Add(any);
        combo.SelectedIndex = 0;
        choices.Single(i => Label(i) == "Private address").PerformClick();
        form.FillRandomAddress(row, vendors, prompt);
        Assert.IsNull(prompt.Message, prompt.Message);
        var first = Convert.ToByte(address.Text.Substring(0, 2), 16);
        Assert.AreEqual(2, first & 3);
        if (use02) Assert.AreEqual((byte)2, first);
        Assert.IsNull(combo.SelectedItem);
        Assert.AreEqual("", combo.Text);
    }

    [STATestMethod]
    public void UnavailableStylesExplainTheProblemWithoutChangingAnyFields()
    {
        using var form = CreateForm();
        using var row = new NetworkConnection(new NetworkAdapter(new TestInterface()), new AdapterAdminService());
        using var vendors = new VendorList(Path.Combine(_folder, "vendors.csv"));
        var previous = new Vendor("A0B1C2", "Previous");
        vendors.ReplaceAll(new[] { previous });
        PermanentAddressReader.Override = _ => null;
        var address = form.Controls.Find("macTextBox", true).Single();
        var combo = (ComboBox)form.Controls.Find("VendorComboBox", true).Single();
        address.Text = "A0-B1-C2-33-44-55";
        combo.Items.Add(previous);
        combo.SelectedIndex = 0;
        var change = form.Controls.Find("ChangeMacButton", true).Single();
        change.Enabled = false;
        void Check(string label, string reason)
        {
            Choices(form).Single(i => Label(i) == label).PerformClick();
            var prompt = new Prompt();
            form.FillRandomAddress(row, vendors, prompt);
            StringAssert.Contains(prompt.Message, reason);
            Assert.AreEqual("A0-B1-C2-33-44-55", address.Text);
            Assert.AreEqual(previous, combo.SelectedItem);
            Assert.AreEqual(previous.ComboText, combo.Text);
            Assert.IsFalse(change.Enabled);
        }
        Check("Same vendor as this adapter", "factory address");
        Check("Brand - Apple", "Apple");
    }
}
