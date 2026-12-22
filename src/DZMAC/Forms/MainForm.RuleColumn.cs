using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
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
                else if (e.Column?.AspectName == nameof(NetworkConnection.Speed)) e.Text = row.Speed;
                else
                {
                    if (e.Column?.AspectName == nameof(NetworkConnection.ConnectionName)) e.Text = row.ConnectionName;
                    if (e.Column?.AspectName == nameof(NetworkConnection.LinkStatus)) e.Text = row.LinkStatus;
                }
            };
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
                // The native column header exposes Text as its accessible name.
                grid.AllColumns.Add(new OLVColumn("Rule / next change", nameof(NetworkConnection.RuleSummary))
                {
                    Name = nameof(NetworkConnection.RuleSummary),
                    AspectGetter = model => model is NetworkConnection { Enabled: true } row ? row.RuleSummary : string.Empty,
                    LastDisplayIndex = grid.AllColumns.Count, IsEditable = false, Hideable = false, Sortable = false
                });
            }
            else grid.AllColumns.Remove(column!);
            grid.RebuildColumns();
            column?.Dispose();
        }

        private static void FitSpeedColumn(DataListView grid, OLVColumn speed, IEnumerable<string> labels, double scale)
        {
            // The classic renderer leaves a six-pixel inset at each edge of the cell.
            var widest = labels.Distinct().Select(label => TextRenderer.MeasureText(label, grid.Font).Width)
                .DefaultIfEmpty(0).Max();
            speed.Width = Math.Max(speed.Width, widest + (int)Math.Ceiling(12 * scale));
        }

        private static void FitRuleColumn(DataListView grid, double scale)
        {
            var rules = grid.Columns.ContainsKey(nameof(NetworkConnection.RuleSummary));

            // Leave room for the headers, including when a vertical scrollbar takes part of the list.
            int Px(int width) => (int)Math.Round(width * scale);
            var columns = grid.Columns.Cast<OLVColumn>().ToArray();
            var excess = columns.Sum(c => c.Width) - grid.ClientSize.Width + Px(2);
            foreach (var (aspect, minimum) in new[]
            {
                (nameof(NetworkConnection.LinkStatus), rules ? 84 : 133),
                (nameof(NetworkConnection.RuleSummary), 114),
                (nameof(NetworkConnection.ConnectionName), 92)
            })
            {
                if (excess <= 0) break;
                var column = columns.FirstOrDefault(c => c.AspectName == aspect);
                if (column == null) continue;
                var reduction = Math.Min(excess, Math.Max(0, column.Width - Px(minimum)));
                column.Width -= reduction;
                excess -= reduction;
            }
        }
    }
}
