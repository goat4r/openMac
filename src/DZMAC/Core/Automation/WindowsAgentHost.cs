using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Dzmac.Cli.Commands;

namespace Dzmac.Core.Automation
{
    /// <summary>The real Windows behind <see cref="AgentRunner"/>.</summary>
    internal sealed class WindowsAgentHost : IAgentHost
    {
        private static readonly TimeSpan GatewayCacheTime = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan MissCacheTime = TimeSpan.FromSeconds(30);

        private readonly Dictionary<string, (string? Mac, DateTime At)> _gateways = new Dictionary<string, (string?, DateTime)>(StringComparer.OrdinalIgnoreCase);
        private VendorList? _vendors;
        private (bool Active, DateTime At)? _hotspot;

        public DateTime UtcNow => DateTime.UtcNow;

        public PauseStatus Pause => AutomationPause.GetStatus();

        public string BootId
        {
            get
            {
                var boot = DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64());
                // Five-minute buckets absorb clock adjustments while the computer is running.
                return boot.Ticks / TimeSpan.FromMinutes(5).Ticks + "";
            }
        }

        public DateTime ConfigStamp => AutomationStore.ConfigWriteTimeUtc;

        public AutomationConfig LoadConfig() => AutomationStore.Load();

        public AgentStateFile LoadState() => AutomationStore.LoadState();

        public void SaveState(AgentStateFile state) => AutomationStore.SaveState(state);

        public byte[]? Secret()
        {
            try
            {
                return AutomationStore.GetOrCreateSecret();
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is System.IO.InvalidDataException)
            {
                Diagnostics.Warning("agent_secret_unavailable", ex.Message);
                return null;
            }
        }

        public IReadOnlyList<AdapterObservation> Observe()
        {
            var list = new List<AdapterObservation>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                    || !Guid.TryParse(nic.Id, out var guid))
                {
                    continue;
                }

                var connected = nic.OperationalStatus == OperationalStatus.Up;
                string? ssid = null;
                string? gateway = null;
                if (connected)
                {
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    {
                        ssid = NetworkIdentityReader.CurrentSsid(guid);
                    }

                    gateway = GatewayMac(nic);
                }

                var bytes = nic.GetPhysicalAddress().GetAddressBytes();
                list.Add(new AdapterObservation
                {
                    Id = guid.ToString("B").ToUpperInvariant(),
                    Name = nic.Name,
                    Description = nic.Description,
                    Kind = AdapterCapabilities.Classify(new AdapterCapabilities.ProbeInput { Description = nic.Description, IfType = (int)nic.NetworkInterfaceType }),
                    Connected = connected,
                    Identity = new NetworkIdentity(ssid, gateway),
                    Live = bytes.Length == 6 ? new MacAddress(MacAddress.MacToString(bytes)) : null,
                    Factory = PermanentAddressReader.TryRead(nic.Id),
                });
            }

            return list;
        }

        public AdapterObservation? WaitForReconnect(string adapterId, TimeSpan timeout)
        {
            var until = DateTime.UtcNow + timeout;
            AdapterObservation? last = null;
            while (true)
            {
                last = Observe().FirstOrDefault(a => string.Equals(a.Id, adapterId, StringComparison.OrdinalIgnoreCase)) ?? last;
                if (last is { Connected: true } || DateTime.UtcNow >= until)
                {
                    return last;
                }

                Thread.Sleep(1000);
            }
        }

        public MacOperationResult Change(AdapterObservation adapter, MacAddress target, string source, string action, int rollbackSeconds)
        {
            using var real = Open(adapter.Id);
            if (AdapterCapabilities.Probe(real) is { Support: MacChangeSupport.Unsupported } capability)
            {
                return new MacOperationResult
                {
                    Success = false,
                    Code = MacResultCodes.Failed,
                    Message = $"{adapter.Name} cannot take a new address: {capability.Reasons.FirstOrDefault()}",
                };
            }

            var options = new MacChangeOptions { Restart = true, Persistent = true, Source = source, Action = action };
            return ConnectionRecovery.Apply(real, target, options, rollbackSeconds);
        }

        public MacOperationResult Restore(AdapterObservation adapter, string source)
        {
            using var real = Open(adapter.Id);
            return MacOperations.Restore(real, new MacChangeOptions { Restart = true, Source = source });
        }

        public MacAddress RandomAddress(AdapterObservation adapter, string mode, bool force02)
        {
            if (!MacGenerator.TryParseMode(mode, out var parsed, out var brand))
            {
                throw new DzmacException($"Unknown random mode '{mode}'.");
            }

            var vendors = parsed == RandomMacMode.LocallyAdministered || parsed == RandomMacMode.KeepVendor ? null : _vendors ??= new VendorList();
            return MacGenerator.Create(parsed, vendors, adapter.Factory, brand, force02);
        }

        public bool HotspotActive()
        {
            if (_hotspot is { } cached && DateTime.UtcNow - cached.At < TimeSpan.FromSeconds(30))
            {
                return cached.Active;
            }

            var state = SupportInfo.ReadHotspot().State;
            var active = state == "on" || state == "transition";
            _hotspot = (active, DateTime.UtcNow);
            return active;
        }

        public IDisposable? EnterPass() => OperationLock.Acquire(TimeSpan.FromSeconds(120), OperationLock.AgentPassName);

        public ISet<string> ConnectedIds()
            => new HashSet<string>(NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == OperationalStatus.Up && Guid.TryParse(nic.Id, out _))
                .Select(nic => Guid.Parse(nic.Id).ToString("B").ToUpperInvariant()), StringComparer.OrdinalIgnoreCase);

        public void Log(string level, string message)
        {
            switch (level)
            {
                case "error":
                    Diagnostics.Error("agent_error", null, message);
                    break;
                case "warning":
                    Diagnostics.Warning("agent_warning", message);
                    break;
                default:
                    Diagnostics.Info("agent_event", ("message", message));
                    break;
            }
        }

        private string? GatewayMac(NetworkInterface nic)
        {
            var key = nic.Id;
            if (_gateways.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < (cached.Mac is null ? MissCacheTime : GatewayCacheTime))
            {
                return cached.Mac;
            }

            var mac = NetworkIdentityReader.GatewayMac(nic, out var gateway);
            if (gateway is null)
            {
                _gateways.Remove(key);
                return null;
            }

            _gateways[key] = (mac, DateTime.UtcNow);
            return mac;
        }

        private static NetworkAdapter Open(string adapterId)
        {
            var adapters = AdapterSelector.All(null);
            var match = adapters.FirstOrDefault(a => Guid.TryParse(a.ConfigId, out var own) && Guid.TryParse(adapterId, out var wanted) && own == wanted);
            foreach (var other in adapters.Where(a => !ReferenceEquals(a, match)))
            {
                other.Dispose();
            }

            return match ?? throw new DzmacException("The adapter is not present any more.");
        }

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();
    }
}
