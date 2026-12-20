using System;
using System.Collections.Generic;
using System.Linq;
using BrightIdeasSoftware;
using Dzmac.Core.Automation;
using Dzmac.DTO;

namespace Dzmac.Forms
{
    internal partial class MainForm
    {
        private void ConfigureRuleColumn()
        {
            ConnectionsGrid!.CellToolTipShowing += (_, e) =>
            {
                if (e.Model is not NetworkConnection row) return;
                if (e.Column?.AspectName == nameof(NetworkConnection.RuleSummary))
                    e.Text = row.Enabled ? row.RuleToolTip : string.Empty;
                else if (ConnectionsGrid.AllColumns.Any(c => c.AspectName == nameof(NetworkConnection.RuleSummary)))
                {
                    if (e.Column?.AspectName == nameof(NetworkConnection.ConnectionName)) e.Text = row.ConnectionName;
                    if (e.Column?.AspectName == nameof(NetworkConnection.LinkStatus)) e.Text = row.LinkStatus;
                }
            };
            Resize += (_, _) => FitRuleColumn(ConnectionsGrid);
        }

        private static bool ReadRuleColumn(IEnumerable<NetworkConnection> rows)
        {
            var summary = AutomationSummary.Read();
            if (summary == null) return false;
            foreach (var row in rows)
            {
                try
                {
                    if (!row.Enabled || !row.CanConfigure || row.Adapter.IsDisabledDevice) continue;
                    var observation = AdapterSnapshot.Observe(row.Adapter.TrafficInterface, row.ObservedMac,
                        summary.NeedsSsid, summary.NeedsGateway);
                    (row.RuleSummary, row.RuleToolTip) = summary.Describe(observation, row.Adapter.ActiveMacAddress);
                }
                catch (Exception)
                {
                    // One disappearing adapter must not prevent the other rows from loading.
                }
            }
            return true;
        }

        internal static void ShowRuleColumn(DataListView grid, bool show)
        {
            var column = grid.AllColumns.FirstOrDefault(c => c.AspectName == nameof(NetworkConnection.RuleSummary));
            if ((column != null) == show) return;

            // A hidden column still appears in ObjectListView's header menu.
            if (show)
            {
                grid.AllColumns.Add(new OLVColumn("Rule / next change", nameof(NetworkConnection.RuleSummary))
                {
                    AspectGetter = model => model is NetworkConnection { Enabled: true } row ? row.RuleSummary : string.Empty,
                    LastDisplayIndex = grid.AllColumns.Count, IsEditable = false, Hideable = false, Sortable = false
                });
            }
            else grid.AllColumns.Remove(column!);
            grid.RebuildColumns();
            column?.Dispose();
        }

        private static void FitRuleColumn(DataListView grid)
        {
            var columns = grid.Columns.Cast<OLVColumn>().ToArray();
            var rule = columns.FirstOrDefault(c => c.AspectName == nameof(NetworkConnection.RuleSummary));
            if (rule == null) return;

            // SizeConnectionColumns scales unknown columns on every resize. Start from the same width each time.
            rule.Width = 128;
            var excess = columns.Sum(c => c.Width) - grid.ClientSize.Width + 2;
            foreach (var aspect in new[] { nameof(NetworkConnection.ConnectionName), nameof(NetworkConnection.LinkStatus) })
            {
                if (excess <= 0) break;
                var column = columns.FirstOrDefault(c => c.AspectName == aspect);
                if (column == null) continue;
                var reduction = Math.Min(excess, Math.Max(0, column.Width - 96));
                column.Width -= reduction;
                excess -= reduction;
            }
        }
    }
}
