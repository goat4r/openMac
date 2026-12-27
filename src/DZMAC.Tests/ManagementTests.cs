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
    public void DelayedLossTriggersRecoveryOnlyAfterFullWindow()
    {
        var ready = true;
        var waited = 0;
        Assert.IsTrue(ConnectionRecovery.AwaitDecision(true, 12, () => ready, null, duration =>
        {
            waited += duration;
            ready = false;
        }));
        Assert.AreEqual(12000, waited);
        Assert.IsFalse(ConnectionRecovery.AwaitDecision(true, 10, () => false, _ => true, _ => Assert.Fail()));
        Assert.IsTrue(ConnectionRecovery.AwaitDecision(false, 10, () => true, _ => false, _ => Assert.Fail()));
        Assert.IsFalse(ConnectionRecovery.AwaitDecision(true, 10, () => true, _ => null, _ => Assert.Fail()));
        Assert.IsFalse(ConnectionRecovery.AwaitDecision(false, 10, () => false, null, _ => Assert.Fail()));
    }

    [TestMethod]
    public void CreateEditAndInspectPresetsPreservesOtherFamilies()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var source = Path.Combine(dir, "input.tpf");
            var edited = Path.Combine(dir, "edited.tpf");
            var combined = Path.Combine(dir, "combined.tpf");
            Run(0, "preset", "create", "Dual", "--ip4", "192.0.2.9/24,192.0.2.10/255.255.255.0",
                "--gw4", "192.0.2.1/7", "--dns4", "192.0.2.1,192.0.2.2", "--ip6", "2001:db8::1/64",
                "--gw6", "2001:db8::2/30", "--dns6", "2001:db8::3", "--proxy", "[2001:db8::5]:8080", "--output", source);
            Run(0, "preset", "edit", "Dual", "--file", source, "--output", edited, "--ip4", "dhcp", "--dns4", "clear");
            var dual = NetworkPresetSettings.Read(source, "Dual");
            Assert.AreEqual(2, dual.Ipv4!.Addresses!.Length);
            Assert.AreEqual("255.255.255.0", dual.Ipv4.Addresses[0].Mask);
            Assert.AreEqual(7, dual.Ipv4.Gateways![0].Metric);
            var changed = NetworkPresetSettings.Read(edited, "Dual");
            Assert.IsTrue(changed.Ipv4!.UseDhcp);
            Assert.IsNull(changed.Ipv4.Gateways);
            Assert.AreEqual(0, changed.Ipv4.Dns!.Length);
            Assert.AreEqual(64, changed.Ipv6!.Addresses![0].Value);
            Assert.AreEqual(30, changed.Ipv6.Gateways![0].Value);
            Assert.AreEqual("2001:db8::3", changed.Ipv6.Dns![0]);
            Assert.AreEqual(8080, changed.Proxy!.Port);
            StringAssert.Contains(Run(0, "preset", "show", "Dual", "--file", edited), "2001:db8::3");
            Run(0, "preset", "create", "Auto", "--file", edited, "--ip6", "dhcp", "--output", combined);
            Assert.AreEqual(2, TpfSerializer.Load(combined).Presets.Count);
            Assert.AreEqual(1, TpfSerializer.Load(source).Presets.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void InvalidNetworkEditsCannotChangeFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        foreach (var pair in new[] { "--ip4 192.0.2.1/33", "--ip6 2001:db8::1/129", "--gw4 192.0.2.1/-1",
            "--gw6 2001:db8::1/65536", "--dns4 192.0.2.1,192.0.2.1", "--proxy invalid", "--ip6 127.0.0.1/64" })
            Run(2, "preset", "create", "Bad", pair.Split(' ')[0], pair.Split(' ')[1], "--output", path);
        Run(2, "preset", "create", "Bad", "--ip4", "dhcp", "--gw4", "192.0.2.1/3", "--output", path);
        Run(2, "preset", "apply", "Automatic IPv4", "1", "--dns4", "clear", "--dry-run");
        Run(0, "preset", "create", "Auto", "--ip4", "dhcp", "--dry-run", "--output", path);
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public void ValidateIndividualEntriesAndAdapterActionsBeforeResolving()
    {
        Run(2, "ip", "test", "add", "192.0.2.1/33", "--dry-run");
        Run(2, "dns", "test", "remove", "2001:db8::1", "--dry-run");
        Run(2, "gateway", "test", "up", "192.0.2.1", "--dry-run");
        Run(2, "traffic", "test", "--count", "0");
        Run(2, "cleanup", "Wi-Fi", "--dry-run");
        Run(2, "cleanup", Guid.NewGuid().ToString());
        Assert.AreEqual(24, PresetEditor.Entries("192.0.2.1/255.255.255.0", false, true).Single().Value);
    }

    [TestMethod]
    public void ConnectedSnapshotDetectsExternalDisableAndReenableWithoutUnplugging()
    {
        var (records, gone) = (RemovedAdapters.ReadRecords, RemovedAdapters.IsGone);
        var spare = new RemovedAdapter(Guid.NewGuid(), "Ethernet 2", "Lab NIC", "spare");
        var active = new RemovedAdapter(Guid.NewGuid(), "Ethernet", "Lab NIC", "active");
        try
        {
            RemovedAdapters.ReadRecords = () => new[] { spare, active };
            RemovedAdapters.IsGone = _ => false;
            var before = RemovedAdapters.Connected(_ => false);
            var disabled = RemovedAdapters.Connected(id => id == spare.InstanceId);
            Assert.IsFalse(disabled.SetEquals(before));
            Assert.IsTrue(disabled.Contains((spare.Id, true)));
            Assert.IsTrue(disabled.Contains((active.Id, false)));
            RemovedAdapters.ReadRecords = () => new[] { active, spare };
            Assert.IsTrue(disabled.SetEquals(RemovedAdapters.Connected(id => id == spare.InstanceId)));
            var enabled = RemovedAdapters.Connected(_ => false);
            Assert.IsTrue(enabled.SetEquals(before));
            Assert.AreEqual(spare.Id, enabled.Except(disabled).Single().Id);
            RemovedAdapters.IsGone = id => id == spare.InstanceId;
            Assert.IsTrue(RemovedAdapters.Connected(_ => false).SetEquals(new[] { (active.Id, false) }));
        }
        finally
        {
            (RemovedAdapters.ReadRecords, RemovedAdapters.IsGone) = (records, gone);
        }
    }

    [TestMethod]
    public void CleanupFindsRemovedAdaptersThatWindowsNoLongerLists()
    {
        var (records, gone, remove) = (RemovedAdapters.ReadRecords, RemovedAdapters.IsGone, RemovedAdapters.RemoveDevice);
        var elevated = CliContext.IsElevatedCheck;
        var absent = new RemovedAdapter(Guid.NewGuid(), "Ethernet 6", "Lab NIC #3", @"PCI\VEN_8086&DEV_10D3\1");
        var present = new RemovedAdapter(Guid.NewGuid(), "Ethernet 5", "Lab NIC #2", @"PCI\VEN_8086&DEV_10D3\2");
        var stored = new List<RemovedAdapter> { absent, present };
        var calls = new List<string>();
        var error = 0;
        try
        {
            RemovedAdapters.ReadRecords = () => stored.ToArray();
            RemovedAdapters.IsGone = instance => instance == absent.InstanceId;
            var connected = RemovedAdapters.Connected(_ => false);
            Assert.AreEqual(stored.Count() - 1, connected.Count);
            Assert.IsFalse(connected.Any(device => device.Id == absent.Id));
            RemovedAdapters.RemoveDevice = instance =>
            {
                calls.Add(instance);
                if (error == 0) stored.RemoveAll(row => row.InstanceId == instance);
                return error;
            };
            CliContext.IsElevatedCheck = () => true;

            var list = Run(0, "cleanup");
            StringAssert.Contains(list, absent.Id.ToString("B").ToUpperInvariant());
            Assert.IsFalse(list.Contains("Ethernet 5"), "A connected adapter is not offered.");
            StringAssert.Contains(Run(0, "cleanup", absent.Id.ToString(), "--dry-run"), "Ethernet 6");
            Run(3, "cleanup", present.Id.ToString(), "--yes");
            Assert.AreEqual(0, calls.Count);

            CliContext.IsElevatedCheck = () => false;
            Run(5, "cleanup", absent.Id.ToString(), "--yes");
            CliContext.IsElevatedCheck = () => true;
            error = 5;
            Run(1, "cleanup", absent.Id.ToString(), "--yes");
            Assert.AreEqual(2, stored.Count);
            error = 0;
            Run(0, "cleanup", absent.Id.ToString(), "--yes");
            CollectionAssert.AreEqual(new[] { absent.InstanceId, absent.InstanceId }, calls);
            Assert.AreSame(present, stored.Single());

            // Plugged back in between listing and removal.
            stored.Add(absent);
            RemovedAdapters.IsGone = _ => false;
            Assert.ThrowsException<InvalidOperationException>(() => RemovedAdapters.Remove(absent));
            Assert.AreEqual(2, calls.Count);
        }
        finally
        {
            (RemovedAdapters.ReadRecords, RemovedAdapters.IsGone, RemovedAdapters.RemoveDevice) = (records, gone, remove);
            CliContext.IsElevatedCheck = elevated;
        }
    }

    [TestMethod]
    public void ConnectedAdaptersAreNeverListedAsRemoved()
    {
        // Reads this computer's own records without changing them.
        var removed = RemovedAdapters.List().Select(adapter => adapter.Id).ToArray();
        foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            if (Guid.TryParse(nic.Id, out var id) && nic.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                CollectionAssert.DoesNotContain(removed, id, nic.Name);
    }

    [TestMethod]
    public void DesktopPreferencesRoundTripIndependentlyOfLegacySettings()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var path = Path.Combine(dir, "settings");
            Assert.IsFalse(DesktopPreferences.Read(path, false).AllAdapters);
            var prefs = new DesktopPreferences { AllAdapters = true, CheckConnection = false };
            prefs.Save(path);
            Assert.IsTrue(DesktopPreferences.Read(path).AllAdapters);
            Assert.IsFalse(DesktopPreferences.Read(path).CheckConnection);
            prefs.CheckConnection = true;
            prefs.Save(path);
            Assert.IsTrue(DesktopPreferences.Read(path).CheckConnection);
            File.WriteAllText(path + ".options", "malformed");
            Assert.IsTrue(DesktopPreferences.Read(path).CheckConnection);
            Assert.IsFalse(File.Exists(path));
            Run(0, "settings", "set", "check-connection", "true", "--dry-run");
            Run(0, "settings", "set", "all-adapters", "false", "--dry-run");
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

    [TestMethod]
    public void HotspotUsesDirectInterfacesOnlyWhenNativeStateIsUnknown()
    {
        bool Never() => throw new InvalidOperationException("Unexpected fallback");
        Assert.IsFalse(SupportInfo.DescribeHotspot("Off", Never).Warn);
        Assert.IsTrue(SupportInfo.DescribeHotspot("On", Never).Warn);
        Assert.AreEqual("transition", SupportInfo.DescribeHotspot("InTransition", Never).State);
        Assert.IsTrue(SupportInfo.DescribeHotspot("Unknown", () => true).Warn);
        Assert.IsFalse(SupportInfo.DescribeHotspot(null, () => false).Warn);
        Assert.AreEqual("unavailable", SupportInfo.DescribeHotspot(null, () => true).State);
    }

    [TestMethod]
    public void HelpListsPresetFieldsAndKeepsUsageReadable()
    {
        var help = CommandRouter.HelpText();
        foreach (var line in help.Split('\n')) Assert.IsTrue(line.TrimEnd().Length <= 105, line);
        StringAssert.Contains(Run(0, "help", "preset"), "--dns6");
        StringAssert.Contains(Run(0, "preset", "--help"), "--address-mode");
        StringAssert.Contains(Run(0, "help", "settings"), "check-connection");
    }

    [TestMethod]
    public void SupportSummaryDoesNotCopyRawDiagnostics()
    {
        var previous = ChangeHistory.Folder;
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            ChangeHistory.Folder = folder;
            ChangeHistory.Append(new ChangeRecord { Connection = "private-connection", Action = "rollback",
                Message = "private-message", Previous = "private-address", Code = "private-code" });
            var report = SupportInfo.Create(Array.Empty<NetworkAdapter>());
            StringAssert.Contains(report, "rollback unknown");
            StringAssert.Contains(report, "Recent OpenMAC application events");
            Assert.IsFalse(report.Contains("private-"));
        }
        finally
        {
            ChangeHistory.Folder = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void ClassicMenusHonorItemAvailabilityEvenWhenTheBackingMenuIsClosed()
    {
        using var parent = new System.Windows.Forms.ToolStripMenuItem("Options");
        using var source = new System.Windows.Forms.ToolStripMenuItem("Show All Adapters") { CheckOnClick = true };
        parent.DropDownItems.Add(source);
        using var menu = new System.Windows.Forms.MenuItem("Options");
        var command = new System.Windows.Forms.MenuItem("Show All Adapters") { Tag = source };
        menu.MenuItems.Add(command);
        Assert.IsFalse(source.Visible);
        Dzmac.Forms.MainForm.SyncNativeMenu(menu);
        Assert.IsTrue(command.Enabled);
        source.PerformClick();
        Dzmac.Forms.MainForm.SyncNativeMenu(menu);
        Assert.IsTrue(command.Checked);
        source.Enabled = false;
        Dzmac.Forms.MainForm.SyncNativeMenu(menu);
        Assert.IsFalse(command.Enabled);
        source.Enabled = true;
        source.Available = false;
        Dzmac.Forms.MainForm.SyncNativeMenu(menu);
        Assert.IsFalse(command.Enabled);
    }

    [TestMethod]
    public void WindowsTunnelIdentifierIsNotAnEthernetAddress()
    {
        const System.Net.NetworkInformation.NetworkInterfaceType tunnel = System.Net.NetworkInformation.NetworkInterfaceType.Tunnel;
        var up = System.Net.NetworkInformation.OperationalStatus.Up;
        Assert.IsTrue(NetworkAdapter.IsIpOnly(tunnel, 8, up));
        Assert.IsTrue(NetworkAdapter.IsIpOnly(tunnel, 0, up));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(tunnel, 6, up));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(tunnel, 8, System.Net.NetworkInformation.OperationalStatus.NotPresent));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, 8, up));
    }

    [TestMethod]
    public void OnlyVirtualInterfacesWithoutHardwareAddressesAreAddedForInspection()
    {
        var up = System.Net.NetworkInformation.OperationalStatus.Up;
        var virtualType = (System.Net.NetworkInformation.NetworkInterfaceType)53;
        Assert.IsTrue(NetworkAdapter.IsIpOnly(virtualType, 0, up));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(virtualType, 6, up));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(virtualType, 0, System.Net.NetworkInformation.OperationalStatus.NotPresent));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(System.Net.NetworkInformation.NetworkInterfaceType.Loopback, 0, up));
        Assert.IsFalse(NetworkAdapter.IsIpOnly(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, 0, up));
        Run(2, "list", "--all", "--physical");
    }

    [TestMethod]
    public void DesktopLaunchValidatesPathsAndPreviewsWithoutApplying()
    {
        var path = Path.Combine(Path.GetTempPath(), "OpenMAC test " + Guid.NewGuid().ToString("N") + ".tpf");
        Run(0, "gui", "--dry-run");
        Run(1, "gui", path, "--dry-run");
        Run(2, "gui", path + ".txt", "--dry-run");
        Run(2, "gui", "one", "two", "--dry-run");
        try
        {
            Run(0, "preset", "defaults", path);
            StringAssert.Contains(Run(0, "gui", path, "--dry-run"), "dry_run");
            Assert.AreEqual(4, TpfSerializer.Load(path).Presets.Count);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void DisabledDevicesUsePresentBusOnlyWhenWindowsHasNoClassification()
    {
        var knownVirtual = new AdapterClassification(false, AdapterClassificationSource.MsftNetAdapter);
        var knownPhysical = new AdapterClassification(true, AdapterClassificationSource.Win32PhysicalAdapter);
        Assert.IsTrue(NetworkAdapterFactory.IsDisabledPhysical(default, @"USB\VID_0BDA&PID_8153"));
        Assert.IsTrue(NetworkAdapterFactory.IsDisabledPhysical(default, @"PCI\VEN_8086"));
        Assert.IsFalse(NetworkAdapterFactory.IsDisabledPhysical(default, @"ROOT\KDNIC"));
        Assert.IsFalse(NetworkAdapterFactory.IsDisabledPhysical(knownVirtual, @"USB\VID_1234"));
        Assert.IsTrue(NetworkAdapterFactory.IsDisabledPhysical(knownPhysical, @"SWD\OTHER"));
    }
}
