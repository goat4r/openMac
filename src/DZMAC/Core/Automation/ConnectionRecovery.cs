using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace Dzmac.Core.Automation
{
    // Compare the same interface before and after restart. An unrelated VPN or Ethernet
    // connection must not cause us to keep a broken configuration.
    internal static class ConnectionRecovery
    {
        internal static bool ShouldUndo(bool wasConnected, bool connected, bool? keep)
            => keep.HasValue ? !keep.Value : wasConnected && !connected;

        private static bool Connected(string id, IPAddress? gateway = null)
        {
            try
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(i =>
                    string.Equals(id, i.Id, StringComparison.OrdinalIgnoreCase));
                if (nic?.OperationalStatus != OperationalStatus.Up) return false;
                var props = nic.GetIPProperties();
                if (!props.UnicastAddresses.Any(u => !IPAddress.IsLoopback(u.Address) &&
                    (u.Address.AddressFamily == AddressFamily.InterNetwork
                        ? !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)
                        : !u.Address.IsIPv6LinkLocal))) return false;
                if (gateway == null) return true;
                if (!props.GatewayAddresses.Any(g => g.Address.Equals(gateway))) return false;
                using var ping = new Ping();
                return ping.Send(gateway, 600)?.Status == IPStatus.Success;
            }
            catch (Exception ex) when (ex is NetworkInformationException || ex is PingException || ex is SocketException)
            {
                Diagnostics.Debug("connection_check_failed", ("reason", ex.Message));
                return false;
            }
        }

        internal static MacOperationResult Apply(NetworkAdapter adapter, MacAddress target,
            MacChangeOptions options, int seconds, Func<int, bool?>? confirm = null)
        {
            if (seconds == 0 || !options.Restart) return MacOperations.Change(adapter, target, options);
            var id = adapter.ConfigId;
            var previous = adapter.ActiveMacAddress;
            var wasConnected = Connected(id);
            var dhcp = wasConnected && adapter.IsDhcpEnabled;
            IPAddress? gateway = null;
            if (wasConnected && IPAddress.TryParse(adapter.GetIpv4Gateways().FirstOrDefault(), out var candidate)
                && Connected(id, candidate)) gateway = candidate;
            var result = MacOperations.Change(adapter, target, options);
            if (!result.Success) return result;

            if (dhcp && !Connected(id))
            {
                var lease = new AdapterAdminService().RenewDhcpLease(adapter);
                if (!lease.IsSuccess) Diagnostics.Warning("dhcp_renew_failed", lease.Message);
            }
            var watch = Stopwatch.StartNew();
            var keep = confirm?.Invoke(seconds);
            var connected = Connected(id, gateway);
            if (confirm == null && wasConnected)
            {
                while (!connected && watch.Elapsed.TotalSeconds < seconds)
                {
                    Thread.Sleep(500);
                    connected = Connected(id, gateway);
                }
            }
            if (!ShouldUndo(wasConnected, connected, keep)) return result;

            var undo = new MacChangeOptions { Source = options.Source, Action = "rollback" };
            var rollback = previous is null ? MacOperations.Restore(adapter, undo)
                : MacOperations.Change(adapter, previous, undo);
            result.Success = false;
            result.Code = rollback.Success && rollback.Code == MacResultCodes.Ok ? "rolled_back" : "rollback_unconfirmed";
            result.Live = rollback.Live;
            result.Note = null;
            result.Message = result.Code == "rolled_back"
                ? "The previous adapter setting was restored."
                : "Could not confirm recovery. " + rollback.Message;
            return result;
        }
    }
}
