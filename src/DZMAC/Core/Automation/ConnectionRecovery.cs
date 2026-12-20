using System;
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

        internal static bool AwaitDecision(bool wasConnected, int seconds, Func<bool> connected,
            Func<int, bool?>? confirm, Action<int> delay)
        {
            var overrideDecision = confirm?.Invoke(seconds);
            if (overrideDecision.HasValue) return !overrideDecision.Value;
            if (!wasConnected) return false;
            // A newly started adapter may report stale lease data. Do not accept the first
            // "up" indication as proof that the connection survived the observation window.
            if (confirm == null) delay(checked(seconds * 1000));
            return ShouldUndo(wasConnected, connected(), null);
        }

        private static bool Connected(string id, IPAddress? gateway = null, bool requireV4 = false)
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
                        : !requireV4 && !u.Address.IsIPv6LinkLocal))) return false;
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
            => Run(adapter, options, seconds, confirm, () => MacOperations.Change(adapter, target, options));

        internal static MacOperationResult Restore(NetworkAdapter adapter, MacChangeOptions options,
            AdapterAdminService admin, int seconds, Func<int, bool?> confirm)
            => Run(adapter, options, seconds, confirm, () => MacOperations.Restore(adapter, options, admin));

        private static MacOperationResult Run(NetworkAdapter adapter, MacChangeOptions options,
            int seconds, Func<int, bool?>? confirm, Func<MacOperationResult> change)
        {
            if (seconds == 0 || !options.Restart) return change();
            var id = adapter.ConfigId;
            var previous = adapter.ActiveMacAddress;
            var wasConnected = Connected(id);
            var hadIpv4 = wasConnected && Connected(id, requireV4: true);
            var dhcp = hadIpv4 && adapter.IsDhcpEnabled;
            IPAddress? gateway = null;
            if (wasConnected && IPAddress.TryParse(adapter.GetIpv4Gateways().FirstOrDefault(), out var candidate)
                && Connected(id, candidate)) gateway = candidate;
            var result = change();
            if (!result.Success) return result;

            if (dhcp && !Connected(id, requireV4: true))
            {
                var lease = new AdapterAdminService().RenewDhcpLease(adapter);
                if (!lease.IsSuccess) Diagnostics.Warning("dhcp_renew_failed", lease.Message);
            }
            if (!AwaitDecision(wasConnected, seconds, () => Connected(id, gateway, hadIpv4), confirm, Thread.Sleep))
                return result;

            var undo = new MacChangeOptions { Source = options.Source, Action = "rollback" };
            var rollback = previous is null ? MacOperations.Restore(adapter, undo)
                : MacOperations.Change(adapter, previous, undo);
            var expected = previous ?? result.Previous;
            var verified = rollback.Success && rollback.Code == MacResultCodes.Ok && expected is not null
                && rollback.Live is not null && expected.Equals(rollback.Live);
            result.Success = false;
            result.Code = verified ? "rolled_back" : "rollback_unconfirmed";
            result.Live = rollback.Live;
            result.Note = null;
            result.Message = result.Code == "rolled_back"
                ? "The previous adapter setting was restored."
                : "Could not verify the previous address. Check the adapter state. " +
                    (rollback.Success ? string.Empty : rollback.Message);
            return result;
        }
    }
}
