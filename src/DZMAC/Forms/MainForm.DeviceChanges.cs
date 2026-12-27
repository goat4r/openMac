using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVNODES_CHANGED = 0x0007;

        // Windows sends a burst of messages for each device. One timer turns them into one check.
        private readonly Timer _deviceChangeTimer = new Timer { Interval = 1000 };
        private HashSet<(Guid Id, bool Disabled)>? _connectedAdapters;

        private void ConfigureDeviceChanges()
        {
            _deviceChangeTimer.Tick += (_, _) => CheckConnectedAdapters();
            Disposed += (_, _) => _deviceChangeTimer.Dispose();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_DEVICECHANGE && m.WParam == (IntPtr)DBT_DEVNODES_CHANGED && !IsDisposed && !Disposing)
                _deviceChangeTimer.Start();
        }

        /// <summary>A refresh replaces the rows, so it waits for running changes and open dialogs.</summary>
        private bool CanRefreshNow => !ActionInProgress && !Application.OpenForms.Cast<Form>().Any(form => form.Modal);

        private async void CheckConnectedAdapters()
        {
            // Keep the timer running until the check can be made.
            if (!CanRefreshNow) return;
            _deviceChangeTimer.Stop();
            if (_connectedAdapters is not { } listed) return;
            try
            {
                var connected = await Task.Run(RemovedAdapters.Connected);
                if (IsDisposed || Disposing || !ReferenceEquals(listed, _connectedAdapters) || connected.SetEquals(listed)) return;
                if (!CanRefreshNow)
                {
                    _deviceChangeTimer.Start();
                    return;
                }

                await RefreshConnectionsBackground();
                // Re-enabled adapters also need a second refresh after link negotiation.
                var added = connected.Except(listed).Where(device => !device.Disabled).Select(device => device.Id).ToList();
                if (added.Count == 0 || IsDisposed) return;

                // A new adapter is listed before it has a link and an address. Show those once they are there.
                await Task.WhenAll(added.Select(id => WaitForLinkAsync(id.ToString("B"), wasUp: true)));
                while (!IsDisposed && !Disposing && !CanRefreshNow) await Task.Delay(1000);
                if (!IsDisposed && !Disposing) await RefreshConnectionsBackground();
            }
            catch (Exception ex) { Diagnostics.Warning("device_change_refresh_failed", null, ("exception", ex.GetType().Name)); }
        }
    }
}
