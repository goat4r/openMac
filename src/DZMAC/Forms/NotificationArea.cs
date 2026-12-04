using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal sealed class NotificationArea : Component
    {
        private const int FrameInterval = 500;
        private readonly Form _window;
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _toggleWindow = new ToolStripMenuItem();
        private readonly Timer _animationTimer = new Timer { Interval = FrameInterval };
        // Picture1(0) is the partial mark. Picture1(3) is the complete, stationary mark.
        private readonly Icon[] _frames = { LoadFrame(3), LoadFrame(2), LoadFrame(1), LoadFrame(0) };
        private bool _windowInTray;
        private bool _showIcon;
        private bool _animateIcon;
        private int _animationStep;

        public NotificationArea(Form window, bool showIcon, bool animateIcon, ToolStripItem[] commands)
        {
            _window = window;
            _showIcon = showIcon;
            _animateIcon = animateIcon;
            _toggleWindow.Click += (_, _) => ToggleWindow();
            _menu.Items.Add(_toggleWindow);
            _menu.Items.AddRange(commands);
            _menu.Items.Add("E&xit", null, (_, _) => _window.Close());
            _menu.Opening += (_, e) =>
            {
                e.Cancel = !WindowAcceptsInput;
                UpdateWindowCommand();
            };
            _icon = new NotifyIcon { Icon = _frames[3], Text = "OpenMAC", ContextMenuStrip = _menu };
            _icon.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && WindowAcceptsInput)
                {
                    ToggleWindow();
                }
            };
            _animationTimer.Tick += (_, _) => AdvanceFrame();
            RefreshIconVisibility();
        }

        private bool WindowAcceptsInput => _window.IsHandleCreated && IsWindowEnabled(_window.Handle);

        public void SetShowIcon(bool showIcon)
        {
            _showIcon = showIcon;
            RefreshIconVisibility();
        }

        public void SetAnimateIcon(bool animateIcon)
        {
            _animateIcon = animateIcon;
            RefreshAnimation();
        }

        public void MoveWindowToTray()
        {
            _windowInTray = true;
            _window.Hide();
            RefreshIconVisibility();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animationTimer.Dispose();
                _icon.Dispose();
                _menu.Dispose();
                foreach (var frame in _frames)
                {
                    frame.Dispose();
                }
            }

            base.Dispose(disposing);
        }

        private void ToggleWindow()
        {
            if (_window.Visible)
            {
                MoveWindowToTray();
                return;
            }

            ShowWindow();
        }

        public void RestoreWindow()
        {
            if (_window.WindowState == FormWindowState.Minimized)
            {
                _window.WindowState = FormWindowState.Normal;
            }

            ShowWindow();
        }

        private void ShowWindow()
        {
            _windowInTray = false;
            _window.Show();
            _window.Activate();
            RefreshIconVisibility();
        }

        private void RefreshIconVisibility()
        {
            UpdateWindowCommand();
            _icon.Visible = _windowInTray || _showIcon;
            RefreshAnimation();
        }

        private void UpdateWindowCommand() => _toggleWindow.Text = _window.Visible ? "&Hide Window" : "&Show Window";

        private void RefreshAnimation()
        {
            if (_icon.Visible && _animateIcon)
            {
                _animationTimer.Start();
            }
            else
            {
                _animationTimer.Stop();
                _icon.Icon = _frames[3];
            }
        }

        private void AdvanceFrame()
        {
            // Each endpoint is shown on two consecutive ticks before direction reverses.
            int cycleLength = 2 * _frames.Length;
            _animationStep = (_animationStep + 1) % cycleLength;
            int index = _animationStep < _frames.Length ? _animationStep : cycleLength - 1 - _animationStep;
            _icon.Icon = _frames[index];
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);

        private static Icon LoadFrame(int index)
        {
            using var stream = typeof(NotificationArea).Assembly.GetManifestResourceStream($"OpenMAC.Tray.Frame{index}.ico")
                ?? throw new InvalidOperationException($"Missing tray animation frame {index}.");
            return new Icon(stream);
        }
    }
}
