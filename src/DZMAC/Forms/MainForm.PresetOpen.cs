using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private const int MaximumPendingPresetOpens = 16;
        private readonly Queue<string?> _pendingPresetOpens = new Queue<string?>();
        private readonly Timer _presetOpenTimer;
        private NotificationArea _notificationArea = null!;

        internal bool QueuePresetOpen(string? path)
        {
            if (Disposing || IsDisposed || _pendingPresetOpens.Count >= MaximumPendingPresetOpens)
            {
                return false;
            }

            _pendingPresetOpens.Enqueue(path);
            _presetOpenTimer.Start();
            return true;
        }

        private void PresetOpenTimer_Tick(object? sender, EventArgs e)
        {
            if (_pendingPresetOpens.Count == 0)
            {
                _presetOpenTimer.Stop();
                return;
            }

            // Delay opening until an active modal editor or file dialog has closed.
            if (!IsHandleCreated || !IsWindowEnabled(Handle))
            {
                return;
            }

            var path = _pendingPresetOpens.Dequeue();
            _presetOpenTimer.Stop();
            _notificationArea.RestoreWindow();
            if (path is not null && LoadPresetFileIfExists(path, mustExist: true))
            {
                InfoTabs!.SelectedTab = PresetsPage;
            }

            if (_pendingPresetOpens.Count != 0 && !IsDisposed)
            {
                _presetOpenTimer.Start();
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);
    }
}
