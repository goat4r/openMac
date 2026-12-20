using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    internal static class DesktopAddressChange
    {
        // Keep the operation mutex on this worker thread across both validation and recovery.
        // MacOperations takes the same reentrant mutex when it performs the write.
        internal static MacOperationResult Apply(AddressPlan plan, string source, bool protect, Func<int, bool?> confirm)
        {
            using var gate = OperationLock.Acquire(TimeSpan.Zero);
            if (gate == null) return Failure(MacResultCodes.Busy, UndoPlanner.Busy);

            NetworkAdapter? adapter = null;
            DesktopAdapter current;
            try
            {
                adapter = NetworkAdapterFactory.GetNetworkAdapters(onlyId: plan.Adapter.Id).FirstOrDefault();
                if (adapter == null) return Failure(MacResultCodes.NotFound, UndoPlanner.Missing);
                var capability = AdapterCapabilities.Probe(adapter);
                var enabled = adapter.AdministrativeStatus is uint status ? status == 1 : adapter.Enabled;
                current = DesktopAdapter.Read(adapter, enabled, adapter.GetLiveLinkAddress(), capability);
            }
            catch (Exception ex)
            {
                adapter?.Dispose();
                Diagnostics.Warning("desktop_adapter_read_failed", null, ("adapter", plan.Adapter.Name), ("exception", ex.GetType().Name));
                return Failure(MacResultCodes.NotFound, UndoPlanner.Missing);
            }

            using (adapter)
            {
                var history = plan.Undoing == null ? Array.Empty<ChangeRecord>() : ChangeHistory.Read(int.MaxValue);
                if (plan.Validate(current, history) is { } reason) return Failure(MacResultCodes.InvalidInput, reason);

                var options = new MacChangeOptions { Action = plan.Action, Source = source };
                if (!plan.Restore)
                    return ConnectionRecovery.Apply(adapter, plan.Target, options, protect ? 30 : 0, confirm);

                var admin = new AdapterAdminService();
                return Restore(plan, source, protect, confirm, () => Connected(current.Id),
                    () => Reset(adapter, admin, plan.Target),
                    previous => MacOperations.Change(adapter, previous, new MacChangeOptions { Source = source, Action = "rollback" }));
            }
        }

        internal static string ResultText(DesktopAdapter adapter, MacOperationResult result)
        {
            if (result.Success || result.Code is MacResultCodes.Busy or MacResultCodes.InvalidInput or MacResultCodes.NotFound
                or "rolled_back" or "rollback_unconfirmed" or MacResultCodes.StillChanged) return result.Message;
            return AgentNotifier.Describe(new ChangeRecord
            {
                Connection = adapter.Name, Code = result.Code, Message = result.Message
            });
        }

        internal static MacOperationResult Failure(string code, string message) =>
            new MacOperationResult { Code = code, Message = message };

        // MacOperations.Restore always records "restore". An undo must remove the override,
        // record exactly one "undo" and offer the same keep/undo decision as a change.
        internal static MacOperationResult Restore(AddressPlan plan, string source, bool protect, Func<int, bool?> confirm,
            Func<bool> connected, Func<MacOperationResult> reset, Func<MacAddress, MacOperationResult> rollback)
        {
            var adapter = plan.Adapter;
            var wasConnected = protect && connected();
            var record = new ChangeRecord
            {
                ConfigId = adapter.Id.ToString("B").ToUpperInvariant(), Connection = adapter.Name,
                Previous = adapter.Address, Requested = plan.Target.ToString(MacAddress.MacDelimiter.Dash),
                Source = source, Action = plan.Action == "undo" ? "undo" : "restore"
            };

            MacOperationResult result;
            using (ChangeHistory.BeginPending(record))
            {
                try { result = reset(); }
                catch (Exception ex)
                {
                    Diagnostics.Warning("undo_restore_failed", ex.Message);
                    result = Failure(MacResultCodes.Failed, $"OpenMAC couldn't restore the original address on {adapter.Name}. Check the connection.");
                }
                result.Previous = adapter.Current;
                result.Requested = plan.Target;
                record.Time = DateTime.Now;
                record.Live = result.Live?.ToString(MacAddress.MacDelimiter.Dash);
                record.Success = result.Success;
                record.Code = result.Code;
                record.Message = result.Message;
                ChangeHistory.Append(record);
            }

            if (!protect || !result.Success || !ConnectionRecovery.AwaitDecision(wasConnected, 30, connected, confirm, Thread.Sleep))
                return result;

            var prior = adapter.Configured ?? adapter.Current!;
            var recovery = rollback(prior);
            var verified = recovery.Success && Equals(prior, recovery.Live);
            return verified
                ? Failure("rolled_back", "The previous adapter setting was restored.")
                : Failure("rollback_unconfirmed", "OpenMAC couldn't confirm the previous address. Check the connection.");
        }

        private static MacOperationResult Reset(NetworkAdapter adapter, AdapterAdminService admin, MacAddress original)
        {
            if (!admin.ResetRegistryMac(adapter).IsSuccess)
                return Failure(MacResultCodes.Failed, $"OpenMAC couldn't remove the address setting on {adapter.Name}.");
            if (!admin.SetAdapterEnabled(adapter, false).IsSuccess || !admin.SetAdapterEnabled(adapter, true).IsSuccess)
                return Failure(MacResultCodes.StateChangeFailed, $"Windows couldn't restart {adapter.Name}. Restart the connection to use its original address.");

            var live = LinkAddressVerification.WaitForAddress(original, adapter.GetLiveLinkAddress);
            if (!Equals(original, live))
            {
                var failure = Failure(live is null ? MacResultCodes.Unconfirmed : MacResultCodes.StillChanged,
                    $"OpenMAC couldn't confirm the original address on {adapter.Name}. Check the connection.");
                failure.Live = live;
                return failure;
            }
            return new MacOperationResult
            {
                Success = true, Live = live,
                Message = $"{adapter.Name} is using its original address {original.ToString(MacAddress.MacDelimiter.Dash)} again."
            };
        }

        private static bool Connected(Guid id)
        {
            try
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => Guid.TryParse(n.Id, out var own) && own == id);
                return nic?.OperationalStatus == OperationalStatus.Up &&
                    nic.GetIPProperties().UnicastAddresses.Any(u => !IPAddress.IsLoopback(u.Address) &&
                        !u.Address.IsIPv6LinkLocal && !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal));
            }
            catch (NetworkInformationException) { return false; }
        }
    }
}
