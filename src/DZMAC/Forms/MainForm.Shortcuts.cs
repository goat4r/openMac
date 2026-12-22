using System;
using System.Linq;
using System.Windows.Forms;
using Dzmac.Controls;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private bool ActionInProgress => _changingMac || _applyingPreset || _changingAdapterState ||
            _changingIpSettings || _isRefreshing || _savingNetworkRule || UseWaitCursor;

        private void ConfigureMacShortcuts()
        {
            var action = _tmacMenu!.MenuItems.Cast<MenuItem>().Single(item => ReferenceEquals(item.Tag, ActionMenu));
            AddMacShortcuts(action, macTextBox!, RandomMacButton!, RandomMacButton_Click,
                RestoreMacButton!, RestoreMacButton_Click, () => ActionInProgress);
            var random = action.MenuItems.Cast<MenuItem>().Single(item => item.Shortcut == Shortcut.CtrlR);
            action.MenuItems.Add(random.Index + 1, RandomStyleMenu());
        }

        internal static void AddMacShortcuts(MenuItem menu, MacTextBox address, Button random, EventHandler onRandom,
            Button restore, EventHandler onRestore, Func<bool> busy)
        {
            menu.MenuItems.Add("-");
            AddMacShortcut(menu, "Ra&ndom MAC Address", Shortcut.CtrlR, random, onRandom, busy);
            AddMacShortcut(menu, "Restore &Original", Shortcut.CtrlShiftR, restore, onRestore, busy);
            // The hex-only KeyPress filter also consumes the edit control's copy and paste characters.
            foreach (var box in address.Controls.OfType<TextBox>())
                box.KeyPress += (_, e) =>
                {
                    if (e.KeyChar is '\x03' or '\x16') e.Handled = false;
                };
        }

        private static void AddMacShortcut(MenuItem menu, string text, Shortcut shortcut, Button button,
            EventHandler handler, Func<bool> busy)
        {
            bool Available() => button.Enabled && !busy();
            var item = new MenuItem(text) { Shortcut = shortcut, ShowShortcut = true };
            menu.MenuItems.Add(item);
            menu.Popup += (_, _) => item.Enabled = Available();
            // PerformClick skips buttons on a hidden tab. Use the same handler from every tab.
            item.Click += (sender, args) =>
            {
                if (Available()) handler(sender, args);
            };
        }
    }
}
