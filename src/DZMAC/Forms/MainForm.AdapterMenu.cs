using System;
using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private void ConfigureAdapterMenu()
        {
            var menu = new ThemedContextMenu();
            components!.Add(menu);
            NetworkConnection? target = null;
            AdapterMenu? values = null;
            MenuItem ActionItem(string text, Action action) => new MenuItem(text, (_, _) =>
            {
                if (!_isRefreshing && target != null && target == _selected) action();
            });

            var current = ActionItem("Copy &current address", () => CopyText(values!.Current!, "Current address copied."));
            var factory = ActionItem("Copy &factory address", () => CopyText(values!.Factory!, "Factory address copied."));
            var command = ActionItem("Copy as &omac command", () => CopyText(values!.Command!, "Address command copied."));
            var automation = ActionItem("Open in &Automation", () => ShowAutomation());
            menu.MenuItems.AddRange(new[]
            {
                current, factory, command, new MenuItem("-"), automation, ActionItem("Adapter &details...", AdapterDetails)
            });

            ConnectionsGrid!.CellRightClick += (_, e) =>
            {
                if (_isRefreshing || e.Model is not NetworkConnection row || e.Item == null) return;
                if (!e.Item.Selected) ConnectionsGrid.SelectedItem = e.Item;
                e.Item.Focused = true;
                if (_selected != row) return;

                target = row;
                var permanent = row.Adapter.InspectionOnly ? null : PermanentAddressReader.TryRead(row.ConfigId);
                values = new AdapterMenu(row.ConfigId, row.ObservedMac, permanent, row.Adapter.InspectionOnly,
                    row.CanConfigure && row.Enabled && !row.Adapter.IsDisabledDevice);
                current.Enabled = values.Current != null;
                factory.Enabled = values.Factory != null;
                command.Enabled = values.Command != null;
                automation.Enabled = values.CanOpenAutomation;
                e.Handled = true;
                menu.Show(ConnectionsGrid, e.Location);
            };
        }
    }
}
