using System.Management;
using System.Net.NetworkInformation;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class MacRotationServiceTests
    {
        private NetworkInterface? _loopback;

        [TestInitialize]
        public void Initialize() => _loopback = Array.Find(
                NetworkInterface.GetAllNetworkInterfaces(),
                n => n.NetworkInterfaceType == NetworkInterfaceType.Loopback);

        [TestMethod]
        public void TryRotateMac_ReturnsRegDenied_WhenEnsureNetworkAddressThrowsUnauthorizedAccess()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var wmi = new FakeWmiClient(resolves: false);
            var registry = new FakeRegistryClient(throwOnEnsure: new UnauthorizedAccessException("access denied"));
            var adapter = new NetworkAdapter(_loopback, null, false, wmi, registry);
            var progress = new NoOpProgress();

            var (Success, Message) = MacRotationService.TryRotateMac(adapter, new MacAddress("020000000001"), true, progress, allowCompatiblePrefixRetry: true);

            Assert.IsFalse(Success);
            Assert.IsTrue(Message.Contains("ERR_REG_DENIED"), $"Expected ERR_REG_DENIED in: {Message}");
        }

        [TestMethod]
        public void TryRotateMac_ReturnsRegDenied_WhenEnsureNetworkAddressThrowsSecurityException()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var wmi = new FakeWmiClient(resolves: false);
            var registry = new FakeRegistryClient(throwOnEnsure: new System.Security.SecurityException("denied"));
            var adapter = new NetworkAdapter(_loopback, null, false, wmi, registry);
            var progress = new NoOpProgress();

            var (Success, Message) = MacRotationService.TryRotateMac(adapter, new MacAddress("020000000001"), true, progress, allowCompatiblePrefixRetry: true);

            Assert.IsFalse(Success);
            Assert.IsTrue(Message.Contains("ERR_REG_DENIED"), $"Expected ERR_REG_DENIED in: {Message}");
        }

        [TestMethod]
        public void TryRotateMac_ReturnsWmiFail_WhenAdapterWmiUnavailable()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var wmi = new FakeWmiClient(resolves: false);
            var registry = new FakeRegistryClient(throwOnEnsure: null);
            var adapter = new NetworkAdapter(_loopback, null, false, wmi, registry);
            var progress = new NoOpProgress();

            var (Success, Message) = MacRotationService.TryRotateMac(adapter, new MacAddress("020000000001"), true, progress, allowCompatiblePrefixRetry: true);

            Assert.IsFalse(Success);
            Assert.IsTrue(Message.Contains("ERR_WMI_FAIL"), $"Expected ERR_WMI_FAIL in: {Message}");
        }

        [TestMethod]
        public void TryRotateMac_ThrowsArgumentNull_WhenProgressIsNull()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var wmi = new FakeWmiClient(resolves: false);
            var registry = new FakeRegistryClient(throwOnEnsure: null);
            var adapter = new NetworkAdapter(_loopback, null, false, wmi, registry);

            Assert.ThrowsException<ArgumentNullException>(() =>
                MacRotationService.TryRotateMac(adapter, new MacAddress("020000000001"), true, progress: null, allowCompatiblePrefixRetry: true));
        }

        [TestMethod]
        public void RegistryMacValues_KeepTheDashedOriginalRecordLikeTmac()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var registry = new RecordingRegistryClient();
            registry.Values["OriginalNetworkAddress"] = "52-54-00-AA-BB-CC";
            var adapter = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), registry);

            Assert.IsTrue(adapter.TryUpdateRegistryMacValue(new MacAddress("021A2B3C4D60"), persistOriginalRecord: false));
            Assert.AreEqual("52-54-00-AA-BB-CC", registry.Values["OriginalNetworkAddress"]);
            Assert.AreEqual("021A2B3C4D60", registry.Values["NetworkAddress"]);

            registry.Values.Remove("NetworkAddress");
            Assert.IsTrue(adapter.TryUpdateRegistryMacValue(new MacAddress("021A2B3C4D61"), persistOriginalRecord: true));
            Assert.AreEqual("52-54-00-AA-BB-CC", registry.Values["OriginalNetworkAddress"]);
            Assert.AreEqual("021A2B3C4D61", registry.Values["NetworkAddress"]);
        }

        [TestMethod]
        public void OriginalRecord_IsWrittenDashedFromTheLiveAddressOnlyWhenAbsent()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var registry = new RecordingRegistryClient();
            var adapter = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), registry);

            Assert.IsFalse(adapter.RecordOriginalAddressIfAbsent(null));
            Assert.IsFalse(registry.Values.ContainsKey("OriginalNetworkAddress"));

            // TMAC records the current address, even an active override, when no record exists.
            Assert.IsTrue(adapter.RecordOriginalAddressIfAbsent(new MacAddress("02AABBCCDD01")));
            Assert.AreEqual("02-AA-BB-CC-DD-01", registry.Values["OriginalNetworkAddress"]);

            registry.Values["OriginalNetworkAddress"] = "02-AA-BB-CC-DD-EE";
            Assert.IsFalse(adapter.RecordOriginalAddressIfAbsent(new MacAddress("525400AABBCC")));
            Assert.AreEqual("02-AA-BB-CC-DD-EE", registry.Values["OriginalNetworkAddress"]);

            // TMAC's GUI replaced an empty record with the live address.
            registry.Values["OriginalNetworkAddress"] = string.Empty;
            Assert.IsTrue(adapter.RecordOriginalAddressIfAbsent(new MacAddress("525400AABBCC")));
            Assert.AreEqual("52-54-00-AA-BB-CC", registry.Values["OriginalNetworkAddress"]);
        }

        [TestMethod]
        public void EmptyNetworkAddressValue_IsNoOverride()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var registry = new RecordingRegistryClient();
            registry.Values["NetworkAddress"] = string.Empty;

            // Windows uses the hardware address; discovery must not fail for every connection.
            var adapter = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), registry);

            Assert.IsNull(adapter.ActiveMacAddress);
        }

        [TestMethod]
        public void RecordMissingOriginalAddresses_SkipsDisabledAndFailingConnectionsAndRecordsTheRest()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var disabledRegistry = new RecordingRegistryClient();
            var failingRegistry = new RecordingRegistryClient();
            var upRegistry = new RecordingRegistryClient();
            var disabled = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), disabledRegistry);
            var failing = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), failingRegistry);
            var up = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), upRegistry);
            var live = new Dictionary<NetworkAdapter, MacAddress?> { [disabled] = null, [up] = new MacAddress("525400AABBCC") };

            // Used by GUI startup and every command that names a connection. A disabled connection has no live address.
            var written = NetworkAdapterFactory.RecordMissingOriginalAddresses(new[] { disabled, failing, up },
                adapter => adapter == failing ? throw new InvalidOperationException("boom") : adapter.RecordOriginalAddressIfAbsent(live[adapter]));

            Assert.AreEqual(1, written);
            Assert.IsFalse(disabledRegistry.Values.ContainsKey("OriginalNetworkAddress"));
            Assert.AreEqual("52-54-00-AA-BB-CC", upRegistry.Values["OriginalNetworkAddress"]);
        }

        [TestMethod]
        public void PersistentOverride_IsStoredAndClearedWithoutTouchingTheAdapterOrRecord()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            // The WMI client cannot resolve the adapter, so any restart attempt would fail the call.
            var registry = new RecordingRegistryClient();
            registry.Values["OriginalNetworkAddress"] = "52-54-00-AA-BB-CC";
            var adapter = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), registry);

            adapter.StoreRegistryMacOverride(new MacAddress("021A2B3C4D61"));
            Assert.AreEqual("021A2B3C4D61", registry.Values["NetworkAddress"]);
            Assert.AreEqual("52-54-00-AA-BB-CC", registry.Values["OriginalNetworkAddress"]);

            adapter.StoreRegistryMacOverride(null);
            Assert.IsFalse(registry.Values.ContainsKey("NetworkAddress"));
            Assert.AreEqual("52-54-00-AA-BB-CC", registry.Values["OriginalNetworkAddress"]);
        }

        [TestMethod]
        public void EnabledStateIgnoresAMissingCableOrWifiNetwork()
        {
            if (_loopback is null)
            {
                Assert.Inconclusive("No loopback interface available.");
            }

            var adapter = new NetworkAdapter(_loopback, null, false, new FakeWmiClient(resolves: false), new RecordingRegistryClient());
            var listed = new[] { _loopback };

            // Listed with administrative state up: enabled, whatever the link is doing.
            Assert.AreEqual(true, adapter.ReadLiveEnabled(() => listed, _ => 1));
            Assert.AreEqual(false, adapter.ReadLiveEnabled(() => listed, _ => 2));
            // Windows stops listing a disabled adapter.
            Assert.AreEqual(false, adapter.ReadLiveEnabled(Array.Empty<NetworkInterface>, _ => 1));
            Assert.IsNull(adapter.ReadLiveEnabled(() => listed, _ => throw new NetworkInformationException(2)));
        }

        [TestMethod]
        [DoNotParallelize]
        public void ResetRegistryMacLeavesTheRestartToTheCaller()
        {
            var original = DeviceStateChanger.ChangeStateImpl;
            var requests = new List<uint>();
            try
            {
                DeviceStateChanger.ChangeStateImpl = (_, state, _) => { requests.Add(state); return 0; };
                var registry = new RecordingRegistryClient();
                registry.Values["NetworkAddress"] = "021A2B3C4D61";
                registry.Values["OriginalNetworkAddress"] = "52-54-00-AA-BB-CC";
                using var adapter = new NetworkAdapter(new UsbInterface(@"USB\VID_1209&PID_0001\LAB"),
                    null, true, new FakeWmiClient(resolves: false), registry);
                typeof(NetworkAdapter).GetField("_registryKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(adapter, @"SYSTEM\FakeClass\0000");

                var result = new AdapterAdminService().ResetRegistryMac(adapter);

                Assert.IsTrue(result.IsSuccess, result.Message);
                Assert.IsFalse(registry.Values.ContainsKey("NetworkAddress"));
                Assert.IsFalse(registry.Values.ContainsKey("OriginalNetworkAddress"));
                Assert.AreEqual(0, requests.Count, "Registry reset must not cycle the device.");
            }
            finally { DeviceStateChanger.ChangeStateImpl = original; }
        }

        [TestMethod]
        [DoNotParallelize]
        public void AnAdapterUnpluggedDuringAChangeIsNotLeftDisabled()
        {
            const string instance = @"USB\VID_1209&PID_0001\LAB";
            var (change, gone) = (DeviceStateChanger.ChangeStateImpl, RemovedAdapters.IsGone);
            var requests = new List<uint>();
            var unplugged = false;
            try
            {
                RemovedAdapters.IsGone = id => id == instance && unplugged;
                DeviceStateChanger.ChangeStateImpl = (_, state, _) =>
                {
                    // Pulled out while OpenMAC is asking for the restart. Windows stores the request all the same.
                    unplugged = true;
                    requests.Add(state);
                    return unchecked((int)0xE000020B); // ERROR_NO_SUCH_DEVINST
                };
                var registry = new RecordingRegistryClient();
                var adapter = new NetworkAdapter(new UsbInterface(instance), null, true, new FakeWmiClient(resolves: false), registry);
                // The stand-in interface supplies the device ID but, unlike a real USB adapter, has no driver key.
                typeof(NetworkAdapter).GetField("_registryKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(adapter, @"SYSTEM\FakeClass\0000");

                var (success, message) = MacRotationService.TryRotateMac(adapter, new MacAddress("024F4D555342"), true, new NoOpProgress(), allowCompatiblePrefixRetry: false);

                Assert.IsFalse(success);
                StringAssert.Contains(message, "was disconnected");
                Assert.AreEqual("not_found", Dzmac.Core.Automation.MacOperations.MapErrorCode(message));
                Assert.IsFalse(registry.Values.ContainsKey("NetworkAddress"), "the unfinished address must not stay stored");
                // One disable, then the enable that clears it. No further restart of the missing adapter.
                CollectionAssert.AreEqual(new[] { DeviceStateChanger.DicsDisable, DeviceStateChanger.DicsEnable }, requests);
            }
            finally
            {
                (DeviceStateChanger.ChangeStateImpl, RemovedAdapters.IsGone) = (change, gone);
            }
        }

        private sealed class UsbInterface : KernelDebugNetworkInterface
        {
            public UsbInterface(string instance)
                : base(Guid.NewGuid(), "Ethernet 6", "Lab USB NIC", "Lab", instance, new InterfaceRow { AdminStatus = 1 }, true, true)
            { }
        }

        [TestMethod]
        public void WifiIsRejoinedOnlyWhenWindowsDoesNotDoItItself()
        {
            // Not listed for a moment after the restart, then idle: ask for the same profile once.
            var manual = new FakeWifi(null, null, WifiRejoin.Disconnected);
            Assert.IsTrue(WifiRejoin.Run(manual, "Home", _ => { }));
            CollectionAssert.AreEqual(new[] { "Home" }, manual.Requests);

            // An automatic profile starts associating during the grace period.
            var automatic = new FakeWifi(null, WifiRejoin.Disconnected, WifiRejoin.Disconnected, 5);
            Assert.IsTrue(WifiRejoin.Run(automatic, "Home", _ => { }));
            Assert.AreEqual(0, automatic.Requests.Count);

            // The interface never comes back: give up without a request.
            var waited = 0;
            var gone = new FakeWifi((int?)null);
            Assert.IsFalse(WifiRejoin.Run(gone, "Home", ms => waited += ms));
            Assert.AreEqual(0, gone.Requests.Count);
            Assert.IsTrue(waited <= 10000, $"waited {waited} ms");

            var refused = new FakeWifi(WifiRejoin.Disconnected) { Accept = false };
            Assert.IsFalse(WifiRejoin.Run(refused, "Home", _ => { }));
            Assert.AreEqual(1, refused.Requests.Count);
        }

        // ── Fake collaborators ───────────────────────────────────────────────────

        private sealed class FakeWifi : IWifiLink
        {
            private readonly int?[] _states;
            private int _next;

            public FakeWifi(params int?[] states) => _states = states;

            public bool Accept { get; set; } = true;
            public List<string> Requests { get; } = new List<string>();
            public string? CurrentProfile() => null;
            public int? State() => _states[Math.Min(_next++, _states.Length - 1)];

            public bool Connect(string profile)
            {
                Requests.Add(profile);
                return Accept;
            }
        }

        private sealed class RecordingRegistryClient : AdapterRegistryClient
        {
            public Dictionary<string, string> Values { get; } = new Dictionary<string, string>();

            public override string TryResolveRegistryKey(string registryClassKey, string configId)
                => @"SYSTEM\FakeClass\0000";

            public override object? ReadValue(string registryKey, string valueName)
                => Values.TryGetValue(valueName, out var value) ? value : null;

            public override bool TryValidateAdapterDescription(string registryKey, string description) => true;

            public override void SetStringValue(string registryKey, string valueName, string value) => Values[valueName] = value;

            public override void DeleteValue(string registryKey, string valueName) => Values.Remove(valueName);

            public override void DeleteKeyTree(string registryKey)
            { }

            public override void EnsureNetworkAddressParameter(string registryKey)
            { }
        }

        private sealed class FakeWmiClient : AdapterWmiClient
        {
            private readonly bool _resolves;

            public FakeWmiClient(bool resolves)
            {
                _resolves = resolves;
            }

            public override bool TryResolveByConfigId(string configId, out ManagementObject? adapter, out ManagementObject? adapterConfig)
            {
                adapter = null;
                adapterConfig = null;
                return _resolves;
            }
        }

        private sealed class FakeRegistryClient : AdapterRegistryClient
        {
            private readonly Exception? _throwOnEnsure;

            public FakeRegistryClient(Exception? throwOnEnsure)
            {
                _throwOnEnsure = throwOnEnsure;
            }

            public override string TryResolveRegistryKey(string registryClassKey, string configId)
                => @"SYSTEM\FakeClass\0000";

            public override object? ReadValue(string registryKey, string valueName) => null;

            public override bool TryValidateAdapterDescription(string registryKey, string description) => true;

            public override void SetStringValue(string registryKey, string valueName, string value)
            { }

            public override void DeleteValue(string registryKey, string valueName)
            { }

            public override void DeleteKeyTree(string registryKey)
            { }

            public override void EnsureNetworkAddressParameter(string registryKey)
            {
                if (_throwOnEnsure is not null)
                {
                    throw _throwOnEnsure;
                }
            }
        }

        private sealed class NoOpProgress : IProgress<string>
        {
            public void Report(string value)
            { }
        }
    }
}