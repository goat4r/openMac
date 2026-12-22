using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal sealed partial class NotificationArea : Component
    {
        private const int FrameInterval = 500;
        private readonly Form _window;
        private readonly NotifyIcon _icon;
        // TMAC's frmTray pops up a native menu; a ContextMenu draws it the same way (Windows Forms' ContextMenuStrip
        // draws its own).
        private readonly ThemedContextMenu _menu = new ThemedContextMenu();
        private readonly MenuItem _toggleWindow = new MenuItem();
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
            _menu.MenuItems.Add(_toggleWindow);
            foreach (var command in commands)
            {
                if (command is ToolStripSeparator)
                {
                    _menu.MenuItems.Add("-");
                    continue;
                }

                var source = command;
                var item = new MenuItem(source.Text, (_, _) => source.PerformClick());
                _menu.MenuItems.Add(item);
                _syncBeforePopup += () => item.Enabled = source.Enabled;
            }

            _menu.MenuItems.Add("E&xit", (_, _) => _window.Close());
            _syncBeforePopup += UpdateWindowCommand;
            _icon = new NotifyIcon { Icon = _frames[3], Text = Dzmac.Core.AppIdentity.AppTitle };
            ConfigureBalloons();
            _icon.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && WindowAcceptsInput)
                {
                    ToggleWindow();
                }
                else if (e.Button == MouseButtons.Right && WindowAcceptsInput)
                {
                    ShowMenu();
                }
            };
            _animationTimer.Tick += (_, _) => AdvanceFrame();
            RefreshIconVisibility();
        }

        internal void AddAutomationCommands(MenuItem open, MenuItem pause, Action beforePopup)
        {
            _menu.MenuItems.Add(1, open);
            _menu.MenuItems.Add(2, pause);
            _syncBeforePopup += beforePopup;
        }

        private Action? _syncBeforePopup;
        private MenuOwner? _menuOwner;

        // Control dispatches WM_MEASUREITEM, WM_DRAWITEM and menu mnemonics to the WinForms
        // MenuItems. It must still be a hidden top-level window for SetForegroundWindow.
        internal sealed class MenuOwner : Control
        {
            internal MenuOwner(ContextMenu menu)
            {
                Visible = false;
                SetTopLevel(true);
                ContextMenu = menu;
            }
        }

        /// <summary>
        ///     VB6 PopupMenu: left-aligned at the cursor, so near the screen edge Windows moves it left and above the cursor
        ///     (TMAC at (1102,779): 972-1280 x 591-779; NotifyIcon's own menu is right-aligned). The hidden owner window is
        ///     brought to the foreground first so the menu closes on an outside click.
        /// </summary>
        private void ShowMenu()
        {
            _menuOwner ??= new MenuOwner(_menu);
            _syncBeforePopup?.Invoke();
            _menu.PrepareForPopup();
            var position = Cursor.Position;
            SetForegroundWindow(_menuOwner.Handle);
            var command = TrackPopupMenuEx(_menu.Handle, 0x0100 /* TPM_RETURNCMD */ | 0x0002 /* TPM_RIGHTBUTTON */,
                position.X, position.Y, _menuOwner.Handle, IntPtr.Zero);
            PostMessage(_menuOwner.Handle, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);
            if (command == 0)
            {
                return;
            }

            FindCommand(_menu, command)?.PerformClick();
        }

        // TrackPopupMenuEx returns a leaf ID even when it came from a submenu.
        internal static MenuItem? FindCommand(Menu menu, int command)
        {
            foreach (MenuItem item in menu.MenuItems)
            {
                if (!item.Enabled || !item.Visible || item.Text == "-") continue;
                if (item.MenuItems.Count != 0)
                {
                    if (FindCommand(item, command) is { } child) return child;
                }
                else if (GetMenuItemID(menu.Handle, item.Index) == command)
                {
                    return item;
                }
            }
            return null;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int TrackPopupMenuEx(IntPtr menu, int flags, int x, int y, IntPtr window, IntPtr parameters);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemID(IntPtr menu, int position);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private bool WindowAcceptsInput => _window.IsHandleCreated && IsWindowEnabled(_window.Handle);

        internal void Notify(string message) => Notify(message, null);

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
                _balloonTimer.Dispose();
                _icon.Dispose();
                _menuOwner?.Dispose();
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
