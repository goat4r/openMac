using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.DTO;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class PseudoAdapterTests : WinFormsTest
{
    // Inherit the real six overrides. NetworkInterface still throws for type, IP properties, statistics, etc.
    private sealed class PseudoInterface : KernelDebugNetworkInterface
    {
        internal bool FailAddressRead { get; set; }

        internal PseudoInterface(string name, bool disabled = false)
            : base(Guid.NewGuid(), name, disabled ? "Wireless LAN" : "Microsoft Kernel Debug Network Adapter",
                string.Empty, disabled ? @"PCI\TEST" : @"ROOT\KDNIC\0000",
                new InterfaceRow { AdminStatus = 1, AddressLength = 6, AddressLow = 0x33221102, AddressHigh = 0x5544 },
                disabled, deviceStarted: !disabled) { }

        public override PhysicalAddress GetPhysicalAddress() =>
            FailAddressRead ? throw new NetworkInformationException() : base.GetPhysicalAddress();
    }

    private static ChangeRecord Change(DesktopAdapter adapter) => new ChangeRecord
    {
        ConfigId = adapter.Id.ToString("B"), Connection = adapter.Name, Action = "change", Success = true,
        Previous = "02-11-22-33-44-00", Requested = adapter.Address
    };

    private sealed class IpOnlyTunnel : NetworkInterface
    {
        public override string Id { get; } = Guid.NewGuid().ToString("B");
        public override string Description => "Tunnel";
        public override OperationalStatus OperationalStatus => OperationalStatus.Up;
        public override NetworkInterfaceType NetworkInterfaceType => NetworkInterfaceType.Tunnel;
        public override PhysicalAddress GetPhysicalAddress() => PhysicalAddress.None;
    }

    [TestMethod]
    public void ConnectedIpOnlyTunnelDoesNotRequireGatewayProperties()
    {
        var observation = AdapterSnapshot.Observe(new IpOnlyTunnel(), null, true, true);
        Assert.IsTrue(observation.Connected);
        Assert.AreEqual(AdapterKind.Virtual, observation.Kind);
        Assert.IsNull(observation.Identity.Primary);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InventoryRowsCannotBeRandomizedUndoneOrReused(bool disabled)
    {
        var nic = new PseudoInterface(disabled ? "Wi-Fi" : "Kernel debugger", disabled);
        using var adapter = new NetworkAdapter(nic, isPhysicalAdapter: disabled);
        Assert.ThrowsException<NotImplementedException>(() => _ = nic.NetworkInterfaceType);
        Assert.ThrowsException<NotImplementedException>(() => nic.GetIPProperties());
        Assert.AreEqual(disabled, adapter.IsDisabledDevice);
        var shown = DesktopAdapter.Read(adapter, true, adapter.ReadObservedMacAddress());
        Assert.AreEqual(disabled ? AdapterKind.WiFi : AdapterKind.Debug, shown.Kind);
        Assert.AreEqual(!disabled, shown.Enabled);
        Assert.IsTrue(shown.InspectionOnly);
        Assert.IsFalse(shown.CanRandomize);
        Assert.AreEqual("02-11-22-33-44-55", shown.Address);
        var change = Change(shown);
        var undo = UndoPlanner.Plan(new[] { change }, new[] { shown }, false);
        Assert.IsNull(undo.Plan);
        Assert.AreEqual(shown.Refusal, undo.Reason);
        Assert.IsNull(UndoPlanner.Reuse(change, new[] { shown }));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RuleSummaryAndDriverVerdictAcceptInventoryRows(bool disabled)
    {
        var nic = new PseudoInterface("Inventory", disabled);
        using var adapter = new NetworkAdapter(nic, isPhysicalAdapter: disabled);
        var observation = AdapterSnapshot.Observe(nic, adapter.ReadObservedMacAddress(), true, true);
        Assert.AreEqual(disabled ? AdapterKind.WiFi : AdapterKind.Debug, observation.Kind);
        Assert.IsFalse(observation.Connected);
        Assert.IsNull(observation.Identity.Primary);
        var config = new AutomationConfig();
        config.Rules.Add(new AddressRule { Name = "Home", Match = new NetworkMatch(MatchKind.Ssid, "Home") });
        var summary = new AutomationSummary(config, new AgentStateFile(), new PauseStatus(PauseMode.None), DateTime.UtcNow);
        Assert.AreEqual(string.Empty, summary.Describe(observation, adapter.ActiveMacAddress).Text);
        var verdict = DriverVerdict.From(AdapterCapabilities.Probe(adapter));
        Assert.AreEqual(disabled ? "Support unknown" : "Unsupported", verdict?.Label);
    }

    [STATestMethod]
    [DataRow(12)]
    [DataRow(50)]
    [DataRow(100)]
    public void RestoredAdapterStaysVisibleBelowTheFirstPage(int count)
    {
        var previous = DesktopTheme.PreferDark;
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(folder, "test.set");
            new TmacSettings(false, false, false, false, false).Save(path);
            using var form = new MainForm(null, path);
            var grid = form.Controls.OfType<ReferenceAdapterList>().Single();
            _ = form.Handle;
            _ = grid.Handle;
            grid.Enabled = false;
            grid.Height = 97;
            var admin = new AdapterAdminService();
            var rows = Enumerable.Range(1, count).Select(i =>
                new NetworkConnection(new NetworkAdapter(new PseudoInterface($"Adapter {i:00}")), admin)).ToList();
            form.NetworkConnections = rows;
            try
            {
                grid.DataSource = rows;
                var last = grid.GetItem(rows.Count - 1);
                var adapter = (NetworkConnection)last.RowObject;
                grid.TopItem = grid.GetItem(0);
                Assert.IsTrue(last.Bounds.Top >= grid.ClientSize.Height);

                form.RestoreSelection(adapter.ConfigId);

                Assert.AreSame(adapter, grid.SelectedObject);
                Assert.IsTrue(last.Bounds.Bottom <= grid.ClientSize.Height, "The restored adapter is below the visible rows.");
            }
            finally { form.Close(); }
        }
        finally
        {
            DesktopTheme.PreferDark = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [STATestMethod]
    public void TraySkipsOnlyTheFailedReadAndKeepsBothInventoryRowsInOrder()
    {
        var failing = new PseudoInterface("Vanished");
        var admin = new AdapterAdminService();
        using var debug = new NetworkConnection(new NetworkAdapter(new PseudoInterface("Debug")), admin);
        using var broken = new NetworkConnection(new NetworkAdapter(failing), admin);
        using var disabled = new NetworkConnection(new NetworkAdapter(new PseudoInterface("Wi-Fi", true), isPhysicalAdapter: true), admin);
        failing.FailAddressRead = true;
        using var log = new StringWriter();
        using var listener = new TextWriterTraceListener(log);
        Trace.Listeners.Add(listener);
        IReadOnlyList<DesktopAdapter> shown;
        try { shown = MainForm.ReadTrayAdapters(new[] { debug, broken, disabled }); }
        finally { Trace.Listeners.Remove(listener); }

        StringAssert.Contains(log.ToString(), "tray_adapter_read_failed");
        StringAssert.Contains(log.ToString(), "Vanished");
        StringAssert.Contains(log.ToString(), nameof(NetworkInformationException));
        Assert.AreEqual("Debug 02-11-22-33-44-55\r\nWi-Fi 02-11-22-33-44-55", TrayActions.Tooltip(shown, Array.Empty<AddressRule>()));
        using var menu = new MenuItem();
        MainForm.PopulateRandomMenu(menu, shown, true, _ => true, _ => Task.CompletedTask);
        Assert.IsFalse(menu.Enabled);
        Assert.AreEqual(0, menu.MenuItems.Count);
    }

    [STATestMethod]
    public void FailedLiveCheckExcludesOnlyThatAdapterFromQuickActions()
    {
        DesktopAdapter Physical(string name) => new DesktopAdapter
        {
            Id = Guid.NewGuid(), Name = name, Current = new MacAddress("021122334455"), Physical = true, Enabled = true
        };
        var broken = Physical("Gone");
        var working = Physical("Ethernet");
        var adapters = new[] { broken, working };
        bool Check(DesktopAdapter adapter) => adapter == broken ? throw new NetworkInformationException() : true;
        using var menu = new MenuItem();
        MainForm.PopulateRandomMenu(menu, adapters, true, Check, _ => Task.CompletedTask);
        Assert.AreEqual(1, menu.MenuItems.Count);
        StringAssert.StartsWith(menu.MenuItems[0].Text, working.Name);
        Assert.IsNull(UndoPlanner.Plan(new[] { Change(broken) }, adapters, false, Check).Plan);
        Assert.IsNotNull(UndoPlanner.Plan(new[] { Change(working) }, adapters, false, Check).Plan);
    }
}
