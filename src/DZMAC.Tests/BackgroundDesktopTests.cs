using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class BackgroundDesktopTests : WinFormsTest
{
    private static DesktopAdapter Wifi() => new DesktopAdapter
    {
        Name = "Wi-Fi", Id = Guid.Parse("{11111111-1111-1111-1111-111111111111}"), Kind = AdapterKind.WiFi,
        Current = new MacAddress("02AABBCCDDEE"), Enabled = true, Physical = true
    };

    [TestMethod]
    public void RandomAddressUsesVendorAndForces02ForWifiOrUserPreference()
    {
        var adapter = Wifi();
        Assert.AreEqual("Change Wi-Fi to a new random address now? The connection will restart.", TrayActions.RandomQuestion(adapter));
        var random = TrayActions.Random(adapter, "005544", false);
        Assert.AreEqual("random", random.Action);
        Assert.IsFalse(random.Restore);
        StringAssert.StartsWith(random.Target.ToString(), "025544");
        Assert.IsNull(random.Validate(Wifi(), Array.Empty<ChangeRecord>()));
        var replacement = Wifi();
        replacement.Kind = AdapterKind.Ethernet;
        Assert.IsNotNull(random.Validate(replacement, Array.Empty<ChangeRecord>()));
        StringAssert.StartsWith(TrayActions.Random(replacement, "005544", true).Target.ToString(), "025544");
        StringAssert.StartsWith(TrayActions.Random(replacement, "005544", false).Target.ToString(), "005544");
    }

    [TestMethod]
    public void RandomMenuOnlyOffersPhysicalEnabledChangeableAdaptersWithAddresses()
    {
        var wifi = Wifi();
        Assert.IsTrue(wifi.CanRandomize);
        wifi.Physical = false;
        Assert.IsFalse(wifi.CanRandomize);
        wifi.Physical = true;
        wifi.Enabled = false;
        Assert.IsFalse(wifi.CanRandomize);
        wifi.Enabled = true;
        wifi.InspectionOnly = true;
        Assert.IsFalse(wifi.CanRandomize);
        wifi.InspectionOnly = false;
        wifi.Kind = AdapterKind.Virtual;
        Assert.IsFalse(wifi.CanRandomize);
        wifi.Kind = AdapterKind.WiFi;
        wifi.Support = MacChangeSupport.Unsupported;
        Assert.IsFalse(wifi.CanRandomize);
        wifi.Support = MacChangeSupport.Likely;
        wifi.Current = null;
        Assert.IsFalse(wifi.CanRandomize);
    }

    [STATestMethod]
    public void TrayMenuRebuildsFromCurrentEligibleAdaptersAndCapturesTheDisplayedTarget()
    {
        var wifi = Wifi();
        wifi.Name = "A&B";
        var stale = Wifi();
        var disabled = Wifi();
        disabled.Enabled = false;
        DesktopAdapter? chosen = null;
        Task Choose(DesktopAdapter adapter)
        {
            chosen = adapter;
            return Task.CompletedTask;
        }
        using var menu = new MenuItem("New random address");
        var adapters = new[] { stale, wifi, disabled };
        MainForm.PopulateRandomMenu(menu, adapters, true, a => a != stale, Choose);
        Assert.IsTrue(menu.Enabled);
        Assert.AreEqual(1, menu.MenuItems.Count);
        Assert.AreEqual("A&&B 02-AA-BB-CC-DD-EE", menu.MenuItems[0].Text);
        menu.MenuItems[0].PerformClick();
        Assert.AreSame(wifi, chosen);
        MainForm.PopulateRandomMenu(menu, adapters, false, _ => true, Choose);
        Assert.IsFalse(menu.Enabled);
        Assert.AreEqual(2, menu.MenuItems.Count);
        MainForm.PopulateRandomMenu(menu, adapters, true, _ => false, Choose);
        Assert.IsFalse(menu.Enabled);
        Assert.AreEqual(0, menu.MenuItems.Count);
    }

    [TestMethod]
    public void TooltipAndRuleNameUseEnabledRulesByAdapterOrKindAndAvoidAmbiguousNames()
    {
        var wifi = Wifi();
        var lan = Wifi();
        lan.Id = Guid.NewGuid();
        lan.Name = "Ethernet";
        lan.Kind = AdapterKind.Ethernet;
        var adapters = new[] { wifi, lan };
        var rule = new AddressRule { Name = "Home Net", Adapter = AdapterSpec.Parse("kind:wifi") };
        var fixedRule = new AddressRule
        {
            Name = "Other", Adapter = AdapterSpec.Parse(wifi.Id.ToString()), Policy = RulePolicy.Fixed,
            FixedAddress = wifi.Current, Enabled = false
        };
        var rules = new[] { rule, fixedRule };
        var record = new ChangeRecord { ConfigId = wifi.Id.ToString(), Requested = wifi.Address };
        Assert.AreEqual("Home Net", TrayActions.RuleName(record, adapters, rules));
        Assert.AreEqual("Wi-Fi 02-AA-BB-CC-DD-EE (rule)\r\nEthernet 02-AA-BB-CC-DD-EE", TrayActions.Tooltip(adapters, rules));
        fixedRule.Enabled = true;
        Assert.IsNull(TrayActions.RuleName(record, adapters, rules));
        rule.Enabled = false;
        Assert.AreEqual("Other", TrayActions.RuleName(record, adapters, rules));
        record.Requested = "02-A0-BB-CC-DD-EE";
        Assert.IsNull(TrayActions.RuleName(record, adapters, rules));
        fixedRule.Enabled = false;
        Assert.IsFalse(TrayActions.Tooltip(adapters, rules).Contains("(rule)"));
        Assert.AreEqual(AppIdentity.AppTitle, TrayActions.Tooltip(Array.Empty<DesktopAdapter>(), rules));
    }

    [TestMethod]
    public void TooltipSkipsMissingAndUnknownAddressesBeforeApplyingTheLengthLimit()
    {
        var missing = Wifi();
        missing.Name = new string('W', 140);
        missing.Current = null;
        var unknown = Wifi();
        unknown.Current = NetworkAdapter.UnknownMacAddress;
        var rules = new[] { new AddressRule { Name = "Home", Adapter = AdapterSpec.Parse("kind:wifi") } };

        Assert.AreEqual(AppIdentity.AppTitle, TrayActions.Tooltip(new[] { missing, unknown }, rules));
        Assert.AreEqual("Wi-Fi 02-AA-BB-CC-DD-EE (rule)", TrayActions.Tooltip(new[] { missing, Wifi(), unknown }, rules));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task TrayRulesRetryALockedFileAndWarnOnlyIfItStaysLocked(bool release)
    {
        var original = AutomationStore.Folder;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var log = new StringWriter();
        using var listener = new TextWriterTraceListener(log);
        try
        {
            AutomationStore.Folder = folder.FullName;
            var config = new AutomationConfig();
            config.Rules.Add(new AddressRule { Name = "Updated" });
            File.WriteAllText(AutomationStore.ConfigPath, config.ToJson());
            var previous = new[] { new AddressRule { Name = "Previous" } };

            using var writer = File.Open(AutomationStore.ConfigPath, FileMode.Open, FileAccess.Write, FileShare.None);
            Trace.Listeners.Add(listener);
            var read = TrayActions.LoadRulesAsync(previous);
            // The first read has failed and the retry delay has yielded.
            Assert.IsFalse(read.IsCompleted);
            if (release) writer.Dispose();
            var rules = await read;

            var warnings = log.ToString().Split(new[] { "Event: tray_rules_unavailable" }, StringSplitOptions.None).Length - 1;
            Assert.AreEqual(release ? 0 : 1, warnings);
            if (release) Assert.AreEqual("Updated", rules.Single().Name);
            else
            {
                Assert.AreSame(previous, rules);
                StringAssert.Contains(log.ToString(), nameof(IOException));
            }
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            AutomationStore.Folder = original;
            folder.Delete(true);
        }
    }

    [STATestMethod]
    public void TrayMenuRefreshContainsAnUnexpectedFailureAndRecoversOnNextPopup()
    {
        IEnumerable<DesktopAdapter> FailingInventory()
        {
            yield return Wifi();
            throw new InvalidOperationException();
        }

        using var menu = new MenuItem();
        using var log = new StringWriter();
        using var listener = new TextWriterTraceListener(log);
        Trace.Listeners.Add(listener);
        try { MainForm.PopulateRandomMenu(menu, FailingInventory(), true, _ => true, _ => Task.CompletedTask); }
        finally { Trace.Listeners.Remove(listener); }

        Assert.IsFalse(menu.Enabled);
        StringAssert.Contains(log.ToString(), "tray_random_menu_failed");
        StringAssert.Contains(log.ToString(), nameof(InvalidOperationException));
        MainForm.PopulateRandomMenu(menu, new[] { Wifi() }, true, _ => true, _ => Task.CompletedTask);
        Assert.IsTrue(menu.Enabled);
        Assert.AreEqual(1, menu.MenuItems.Count);
    }

    [STATestMethod]
    public void FrameworkTooltipFitsTheNativeBufferAndShortensWithoutSplittingPairs()
    {
        using var icon = new NotifyIcon();
        var wifi = Wifi();
        wifi.Name = new string('W', 140);
        var text = TrayActions.Tooltip(new[] { wifi }, Array.Empty<AddressRule>());
        Assert.AreEqual(127, text.Length);
        StringAssert.EndsWith(text, "\u2026");
        NotificationArea.SetTooltip(icon, text);
        Assert.AreEqual(text, icon.Text);
        NotificationArea.SetTooltip(icon, "Short");
        Assert.AreEqual("Short", icon.Text);
        Assert.AreEqual(new string('a', 61) + "\u2026", TrayActions.Truncate(new string('a', 61) + "\U0001F600xyz", 63));
    }

    [STATestMethod]
    public void BalloonSelectsExactRecordAndClearsFiltersWhenHistoryIsAlreadyOpen()
    {
        var wifi = Wifi();
        var time = new DateTime(2026, 12, 2);
        var one = new ChangeRecord { Connection = wifi.Name, Source = "rule", Time = time, Message = "First" };
        ChangeRecord Second() => new ChangeRecord
        {
            Connection = wifi.Name, Time = time, Source = "rule", ConfigId = wifi.Id.ToString(), Requested = wifi.Address,
            Message = "Second", Success = true
        };
        var rows = new[] { one, Second() };
        using var window = new HistoryWindow(rows, new[] { wifi }, Second());
        var list = Descendants(window).OfType<ListView>().Single();
        var detail = (TextBox)window.Controls.Find("Message", true).Single();
        var search = (TextBox)window.Controls.Find("Search", true).Single();
        var adapter = (ComboBox)window.Controls.Find("Adapter", true).Single();
        var source = (ComboBox)window.Controls.Find("Source", true).Single();
        var problems = Descendants(window).OfType<CheckBox>().Single();
        var reuse = Descendants(window).OfType<Button>().Single(b => b.Text.Contains("again"));
        Assert.AreEqual("Change history", list.AccessibleName);
        Assert.AreEqual("Change details", detail.AccessibleName);
        Assert.AreEqual("Search change history", search.AccessibleName);
        Assert.AreEqual("Adapter", adapter.AccessibleName);
        Assert.AreEqual("Source", source.AccessibleName);
        Assert.AreEqual(8, list.Columns.Count);
        Assert.AreEqual("Requested", list.Columns[4].Text);
        Assert.AreEqual("Result", list.Columns[6].Text);
        Assert.AreEqual("All", adapter.Text);
        Assert.AreEqual(2, adapter.Items.Count);
        Assert.AreSame(rows[1], list.SelectedItems[0].Tag);
        Assert.AreEqual("Second", detail.Text);
        Assert.IsTrue(reuse.Enabled);
        problems.Checked = true;
        Assert.AreEqual(1, list.Items.Count);
        Assert.AreEqual("First", detail.Text);
        Assert.IsFalse(reuse.Enabled);
        source.SelectedIndex = 1;
        search.Text = "nothing";
        Assert.AreEqual(0, list.Items.Count);
        window.Reload(rows, Array.Empty<DesktopAdapter>(), Second());
        Assert.AreSame(rows[1], list.SelectedItems[0].Tag);
        Assert.IsFalse(reuse.Enabled);
        Assert.AreEqual("Everything", source.Text);
        Assert.AreEqual("", search.Text);
        Assert.IsFalse(problems.Checked);
        window.Reload(Array.Empty<ChangeRecord>(), new[] { wifi });
        Assert.AreEqual("No changes have been recorded.", detail.Text);
    }

    [STATestMethod]
    public void UseAgainPassesTheSelectedRequestedAddressToTheConfirmationPath()
    {
        var wifi = Wifi();
        var row = new ChangeRecord
        {
            Connection = wifi.Name, ConfigId = wifi.Id.ToString(), Success = true,
            Requested = "02-11-22-33-44-55", Live = wifi.Address
        };
        using var window = new HistoryWindow(new[] { row }, new[] { wifi });
        var plans = new List<AddressPlan>();
        window.Reuse = plan =>
        {
            plans.Add(plan);
            return Task.CompletedTask;
        };
        window.ReuseSelectedAsync().GetAwaiter().GetResult();
        Assert.AreEqual(new MacAddress(row.Requested), plans.Single().Target);
        Assert.AreSame(wifi, plans.Single().Adapter);
        window.Reload(new[] { row }, Array.Empty<DesktopAdapter>());
        window.ReuseSelectedAsync().GetAwaiter().GetResult();
        Assert.AreEqual(1, plans.Count);
    }

    [STATestMethod]
    public void HistoryFontChangeToleratesRemovedColumns()
    {
        using var window = new HistoryWindow(Array.Empty<ChangeRecord>(), Array.Empty<DesktopAdapter>());
        var list = Descendants(window).OfType<ListView>().Single();
        using var font = new Font(list.Font, FontStyle.Bold);
        list.Columns.RemoveAt(0);
        list.Font = font;
        list.Columns.Clear();
        list.ResetFont();
    }

    [STATestMethod]
    public void HistoryLayoutFitsInBothThemesAtAllScales()
    {
        var previous = DesktopTheme.PreferDark;
        try
        {
            foreach (var dark in new[] { false, true })
            foreach (var scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
            {
                DesktopTheme.PreferDark = dark;
                using var window = new HistoryWindow(Array.Empty<ChangeRecord>(), Array.Empty<DesktopAdapter>());
                DesktopTheme.Apply(window);
                window.AutoScaleMode = AutoScaleMode.None;
                using var font = new Font(window.Font.FontFamily, window.Font.Size * scale);
                window.Font = font;
                window.Scale(new SizeF(scale, scale));
                window.PerformLayout();
                foreach (var child in Descendants(window)) child.PerformLayout();
                CheckLayout(window, $"scale={scale}, dark={dark}");
                window.MinimumSize = Size.Empty;
                window.ClientSize = new Size(1024, window.ClientSize.Height);
                window.PerformLayout();
                foreach (var child in Descendants(window)) child.PerformLayout();
                CheckLayout(window, $"1024px scale={scale}, dark={dark}");
            }
        }
        finally { DesktopTheme.PreferDark = previous; }
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static void CheckLayout(Control parent, string context)
    {
        foreach (Control child in parent.Controls)
        {
            var tag = $"{context} {child.GetType().Name} {child.Text} {child.Bounds}";
            Assert.IsTrue(child.Width > 0 && child.Height > 0 && parent.ClientRectangle.Contains(child.Bounds),
                $"{tag} outside {parent.ClientRectangle}");
            foreach (Control other in parent.Controls)
                if (child != other) Assert.IsFalse(child.Bounds.IntersectsWith(other.Bounds), $"{tag} overlaps {other.Bounds}");
            if (child is Label or Button or CheckBox)
            {
                var size = child.GetPreferredSize(Size.Empty);
                Assert.IsTrue(size.Width <= child.Width && size.Height <= child.Height, $"{tag} needs {size}");
            }
            if (child is TextBox or ComboBox) Assert.IsTrue(child.Height >= child.Font.Height, tag);
            if (child is ListView list)
                foreach (ColumnHeader header in list.Columns)
                    Assert.IsTrue(TextRenderer.MeasureText(header.Text, list.Font).Width + 8 <= header.Width, tag + header.Text);
            if (child is ComboBox combo)
                foreach (var item in combo.Items)
                    Assert.IsTrue(TextRenderer.MeasureText(item.ToString(), combo.Font).Width + SystemInformation.VerticalScrollBarWidth <= combo.Width, tag);
            CheckLayout(child, context);
        }
    }
}
