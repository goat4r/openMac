using System.Windows.Forms;
using Dzmac.Cli.Commands;
using Dzmac.Core;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class DesktopStartupTests : WinFormsTest
{
    [TestMethod]
    public void CleanupPreservesOtherCommandsAndOnlyRemovesThisInstall()
    {
        const string folder = @"C:\Program Files (x86)\OpenMAC";
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string name = "OpenMAC Desktop";
        var path = @"Software\OpenMAC-Tests-" + Guid.NewGuid().ToString("N");
        var user = Microsoft.Win32.Registry.CurrentUser;
        try
        {
            using var profile = user.CreateSubKey(path);
            DesktopStartup.RemoveOwned(profile, folder);
            Assert.IsNull(profile.OpenSubKey(run));
            using var key = profile.CreateSubKey(run);
            var portable = DesktopStartup.Command(@"D:\Portable");
            key.SetValue(name, portable);
            DesktopStartup.RemoveOwned(profile, folder);
            Assert.AreEqual(portable, key.GetValue(name));
            key.SetValue("Other", "keep");
            key.SetValue(name, DesktopStartup.Command(folder));
            DesktopStartup.RemoveOwned(profile, folder);
            Assert.IsNull(key.GetValue(name));
            Assert.AreEqual("keep", key.GetValue("Other"));
        }
        finally { user.DeleteSubKeyTree(path, false); }
    }

    [TestMethod]
    public void StartupRecognizesOnlyTheExactCommandForThisCopy()
    {
        const string folder = @"C:\Program Files (x86)\OpenMAC";
        var command = DesktopStartup.Command(folder);
        Assert.AreEqual("\"C:\\Program Files (x86)\\OpenMAC\\omac.exe\" gui", command);
        Assert.IsTrue(DesktopStartup.Owns(command.ToUpperInvariant(), folder));
        Assert.IsFalse(DesktopStartup.Owns(null, folder));
        Assert.IsFalse(DesktopStartup.Owns(command + " extra", folder));
        Assert.IsFalse(DesktopStartup.Owns(command, @"D:\OpenMAC"));
        Assert.IsFalse(DesktopStartup.Owns(new[] { command }, folder));
    }

    [TestMethod]
    public void StartupPreviewsDoNotChangeTheCurrentPreference()
    {
        var before = DesktopStartup.Enabled;
        foreach (var value in new[] { "true", "false", "bad" })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var result = CommandRouter.Run(new[] { "settings", "set", "start-with-windows", value, "--dry-run", "--json" }, output, error);
            Assert.AreEqual(value == "bad" ? 2 : 0, result, output + error.ToString());
            Assert.AreEqual(before, DesktopStartup.Enabled);
        }
    }

    [STATestMethod]
    public void VendorBatchesKeepSelectionAndOrderAndNeverAppendDuplicates()
    {
        var vendors = Enumerable.Range(0, 451).Select(i => new Vendor(i.ToString("X6"), $"Vendor {i}")).ToList();
        using var combo = new ComboBox { DisplayMember = nameof(Vendor.ComboText) };
        _ = combo.Handle;
        MainForm.AppendVendorBatch(combo, vendors);
        Assert.IsTrue(combo.Items.Count > 0 && combo.Items.Count < vendors.Count);
        combo.SelectedIndex = 3;
        for (int i = 0; i < 5; i++) MainForm.AppendVendorBatch(combo, vendors);
        CollectionAssert.AreEqual(vendors, combo.Items.Cast<Vendor>().ToList());
        Assert.AreEqual(3, combo.SelectedIndex);
        combo.Items.Clear();
        MainForm.AppendVendorBatch(combo, new List<Vendor> { vendors[44] });
        Assert.AreEqual(vendors[44], combo.Items[0]);
    }
}
