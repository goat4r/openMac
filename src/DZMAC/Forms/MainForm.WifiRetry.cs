using System;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private async Task ChangeAddressAsync(NetworkConnection selected, MacAddress target, MacChangeOptions options, bool protect)
        {
            Task<(NetworkConnection Connection, MacAddress Target)?> Attempt(NetworkConnection connection, MacAddress address, MacChangeOptions attemptOptions)
                => RunMacOperationAsync(connection, TmacMacChange.ChangingCell, () =>
                {
                    var result = ConnectionRecovery.Apply(connection.Adapter, address, attemptOptions, protect ? 30 : 0, ConfirmChange);
                    if (result.Success)
                        return MacOperationOutcome.Succeeded(result.Note is null
                            ? TmacMacChange.ChangeSuccessText
                            : TmacMacChange.ChangeSuccessText + Environment.NewLine + Environment.NewLine + result.Note);

                    var retry = WifiRetryPlan.Create(result);
                    return MacOperationOutcome.Failed(result.Message, retry);
                }, TmacMacChange.ChangedCell, TmacMacChange.ChangeFailedCell, TmacMacChange.ChangeSuccessTitle, TmacMacChange.ChangeFailedTitle);

            var next = await Attempt(selected, target, options);
            if (next is { } retry)
            {
                await Attempt(retry.Connection, retry.Target, WifiRetryPlan.RetryOptions(options));
            }
        }

        private (NetworkConnection, MacAddress)? ShowMacResult(NetworkConnection attempted, MacOperationOutcome outcome, string title)
        {
            // Refresh replaces and disposes the previous connection objects. A failed attempt can also restore the factory address.
            var current = _selected;
            if (outcome.Retry is { } retry && current is { Enabled: true, CanConfigure: true } && !current.Adapter.IsDisabledDevice
                && string.Equals(attempted.ConfigId, current.ConfigId, StringComparison.OrdinalIgnoreCase))
            {
                using var dialog = new WifiRefusedDialog(retry, current.ActiveMac);
                if (dialog.ShowDialog(this) == DialogResult.Retry && ReferenceEquals(current, _selected))
                    return (current, retry.Target);
            }
            else
            {
                AppMessageBox.Show(this, outcome.Message, title, MessageBoxButtons.OK, outcome.Icon);
            }
            return null;
        }

        private T RunForCurrentAdapter<T>(NetworkConnection connection, Func<T> operation)
        {
            // Check after waiting for other writers. MacOperations takes this same reentrant mutex on the worker thread.
            using var gate = OperationLock.Acquire(TimeSpan.FromSeconds(90));
            if (gate is null) throw new AppException("Another change is still running. Try again in a minute.");

            RequireCurrentAdapter(connection);
            return operation();
        }

        private void RequireCurrentAdapter(NetworkConnection connection)
        {
            var adapter = connection.Adapter;
            bool enabled;
            try { enabled = TrafficCounters.ReadAdminStatus(adapter.TrafficInterface) == 1; }
            catch (NetworkInformationException) { enabled = adapter.IsAdapterEnabled(); }
            var live = adapter.GetLiveLinkAddress();
            var selected = (NetworkConnection?)Invoke(new Func<NetworkConnection?>(() => _selected));
            if (!ReferenceEquals(connection, selected) || !DesktopChangeTarget.Matches(connection.ConfigId, selected?.ConfigId,
                connection.ActiveMac, live, enabled && connection.Enabled, connection.CanConfigure, adapter.IsDisabledDevice))
                throw new AppException("The connection or its address changed, or the adapter is unavailable. Refresh the list and try again.");
        }
    }
}
