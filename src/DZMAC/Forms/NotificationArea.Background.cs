using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Forms
{
    internal sealed partial class NotificationArea
    {
        private readonly Queue<(string Message, Action? Click)> _balloons = new Queue<(string, Action?)>();
        private readonly Timer _balloonTimer = new Timer { Interval = 30000 };

        internal void AddQuickActions(MenuItem random, MenuItem undo, Action beforePopup)
        {
            _menu.MenuItems.Add(3, random);
            _menu.MenuItems.Add(4, undo);
            _syncBeforePopup += beforePopup;
        }

        internal void SetTooltip(string text) => SetTooltip(_icon, text);

        internal static void SetTooltip(NotifyIcon icon, string text)
        {
            if (icon.Text == text) return;
            // Framework 4.8 still checks the old 63-character limit in the setter,
            // although its native NOTIFYICONDATA has the full 128-character buffer.
            if (text.Length > 63)
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                try
                {
                    if (typeof(NotifyIcon).GetField("text", flags) is { } field &&
                        typeof(NotifyIcon).GetMethod("UpdateIcon", flags) is { } update)
                    {
                        field.SetValue(icon, TrayActions.Truncate(text, 127));
                        if (icon.Visible) update.Invoke(icon, new object[] { true });
                        return;
                    }
                }
                catch (Exception ex) when (ex is MemberAccessException or TargetInvocationException or System.Security.SecurityException)
                {
                    Diagnostics.Debug("tray_tooltip_shortened", ("reason", ex.Message));
                }
            }
            icon.Text = TrayActions.Truncate(text, 63);
        }

        // NotifyIcon reports clicks without a record ID. Display one at a time so
        // a burst of changes cannot redirect the first click to the last record.
        private void ConfigureBalloons()
        {
            _icon.BalloonTipClicked += (_, _) => FinishBalloon(true);
            _icon.BalloonTipClosed += (_, _) => FinishBalloon(false);
            _balloonTimer.Tick += (_, _) => FinishBalloon(false);
        }

        internal void Notify(string message, Action? click)
        {
            if (!_icon.Visible || string.IsNullOrWhiteSpace(message)) return;
            _balloons.Enqueue((message, click));
            if (_balloons.Count == 1) ShowNextBalloon();
        }

        private void FinishBalloon(bool clicked)
        {
            if (!_balloonTimer.Enabled || _balloons.Count == 0) return;
            _balloonTimer.Stop();
            var balloon = _balloons.Dequeue();
            if (clicked) balloon.Click?.Invoke();
            if (!_window.IsDisposed && _balloons.Count != 0 && !_balloonTimer.Enabled) ShowNextBalloon();
        }

        private void ShowNextBalloon()
        {
            if (!_icon.Visible)
            {
                _balloons.Clear();
                return;
            }

            _balloonTimer.Start();
            _icon.ShowBalloonTip(4000, "OpenMAC", TrayActions.Truncate(_balloons.Peek().Message, 220), ToolTipIcon.Info);
        }
    }
}
