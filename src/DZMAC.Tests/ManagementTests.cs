using Dzmac.Cli.Commands;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Core.Presets;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class ManagementTests
{
    private static string Run(int expected, params string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = CommandRouter.Run(arguments.Concat(new[] { "--json" }).ToArray(), output, error);
        var json = output.ToString().Trim();
        Assert.AreEqual(expected, exit, json + error);
        Assert.IsTrue(json.StartsWith("{") && json.EndsWith("}") && !json.Contains("\n"), json);
        StringAssert.Contains(json, expected == 0 ? "\"ok\":true" : "\"ok\":false");
        return json;
    }

    [TestMethod]
    public void StoredValuesIgnoreMalformedTypesAndLengths()
    {
        foreach (var value in new object?[] { null, 7, new byte[6], new[] { "abc" }, "", "ABC", "gggggggggggg",
            "001122334455X", new string('A', 30000), "00112233\0ABB" })
            Assert.IsNull(NetworkAdapter.ParseStoredAddress(value));
        Assert.AreEqual("00112233AABB", NetworkAdapter.ParseStoredAddress("00:11:22:33:aa:bb")!.ToString());
    }

    [TestMethod]
    public void RecoveryOnlyUndoesLostConnectivityOrExplicitUndo()
    {
        Assert.IsTrue(ConnectionRecovery.ShouldUndo(true, false, null));
        Assert.IsFalse(ConnectionRecovery.ShouldUndo(true, true, null));
        Assert.IsFalse(ConnectionRecovery.ShouldUndo(false, false, null));
        Assert.IsFalse(ConnectionRecovery.ShouldUndo(true, false, true));
        Assert.IsTrue(ConnectionRecovery.ShouldUndo(true, true, false));
    }

    [TestMethod]
    public void UnknownCommandsAndInvalidOptionsFailBeforeExecuting()
    {
        Run(2, "unknown");
        Run(2, "restart", "1", "--dryrun", "--dry-run");
        Run(2, "restore-all", "unexpected", "--dry-run");
        Run(2, "settings", "set", "tray", "false", "--dry-run=false");
        Run(2, "history", "--count", "1", "--count", "2");
        Run(2, "history", "--count");
        Run(2, "restart", "1", "--timeout", "0", "--dry-run");
        Run(2, "enable", "1", "--timeout", "301", "--dry-run");
        Run(2, "version", "--result-file", "reserved.txt");
        Run(2, "report", "--output");
        Run(2, "vendor", "lookup", "foo");
        Run(2, "update", "install");
    }

    [TestMethod]
    public void VerbHelpAndVersionHaveSingleObjectOutput()
    {
        foreach (var verb in new[] { "ip", "dns", "gateway", "dhcp", "proxy", "report", "preset", "vendor",
            "settings", "update", "history", "privacy", "hotspot", "support-info" })
            StringAssert.Contains(Run(0, "help", verb), "omac " + verb);
        StringAssert.Contains(Run(0, "version"), AppIdentity.VersionText);
    }

    [TestMethod]
    public void NetworkVerbsValidateWithoutOpeningAdapters()
    {
        Run(2, "ip", "test", "bad", "--dry-run");
        Run(2, "gateway", "test", "not-a-gateway/1", "--dry-run");
        Run(2, "dhcp", "test", "invalid", "--dry-run");
        Run(2, "dns", "test", "not-an-ip", "--dry-run");
        Run(2, "ip", "test", "2001:db8::1/150", "--ipv6", "--dry-run");
        _ = Dzmac.Cli.CliHandler.ParseNetworkChange("-i", "192.0.2.3/255.255.255.0");
        _ = Dzmac.Cli.CliHandler.ParseNetworkChange("-d6", "2001:db8::1");
        _ = Dzmac.Cli.CliHandler.ParseNetworkChange("-rn6", null);
    }

    [TestMethod]
    public void PreviewNeverClearsHistory()
    {
        var old = ChangeHistory.Folder;
        var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            ChangeHistory.Folder = temp;
            ChangeHistory.Append(new ChangeRecord { Connection = "lab" });
            Run(0, "history", "clear", "--yes", "--dry-run");
            Run(2, "history", "clear");
            StringAssert.Contains(Run(0, "history", "--count=1"), "lab");
        }
        finally
        {
            ChangeHistory.Folder = old;
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [TestMethod]
    public void FreshPresetsRoundTripAndRefuseOverwrite()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tpf");
        try
        {
            Run(0, "preset", "defaults", path, "--dry-run");
            Assert.IsFalse(File.Exists(path));
            Run(0, "preset", "defaults", path);
            StringAssert.Contains(Run(0, "preset", "list", "--file", path), "Automatic IPv4");
            StringAssert.Contains(Run(0, "preset", "show", "Original MAC Address", "--file", path), "Original");
            Run(1, "preset", "defaults", path);
            Assert.AreEqual(4, TpfSerializer.Load(path).Presets.Count);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void PresetEditsCreateSeparateFilesAndPreserveNetworkSettings()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var original = Path.Combine(dir, "default.tpf");
            var renamed = Path.Combine(dir, "renamed.tpf");
            var reduced = Path.Combine(dir, "reduced.tpf");
            Run(0, "preset", "defaults", original);
            Run(0, "preset", "rename", "Automatic IPv4", "Office", "--file", original, "--output", renamed);
            Run(0, "preset", "remove", "Sample Network", "--file", renamed, "--output", reduced);
            Run(2, "preset", "import", original, "--file", reduced, "--output", Path.Combine(dir, "duplicate.tpf"));
            Assert.IsTrue(NetworkPresetSettings.Read(reduced, "Office").Ipv4!.UseDhcp);
            Assert.AreEqual(3, TpfSerializer.Load(reduced).Presets.Count);
            Assert.AreEqual("Automatic IPv4", TpfSerializer.Load(original).Presets[3].Name);
            Run(0, "preset", "associate", "--dry-run");
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void PreviewDoesNotWriteReportsOrSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Run(0, "settings", "export", path, "--dry-run");
        Run(0, "support-info", "--output", path, "--dry-run");
        Run(0, "report", "--output", path, "--dry-run");
        Run(0, "update", "install", "--dry-run");
        Assert.IsFalse(File.Exists(path));
    }
}
