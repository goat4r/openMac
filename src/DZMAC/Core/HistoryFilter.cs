using System;
using System.Collections.Generic;
using System.Linq;
using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    internal static class HistoryFilter
    {
        internal static readonly string[] Sources =
            { "Everything", "You", "Command line", "Rules", "Schedules", "Tray", "Presets", "Undo" };

        internal static string[] Adapters(IEnumerable<ChangeRecord> history) => history.Select(r => r.Connection)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        internal static bool RolledBack(ChangeRecord row) => row.Action == "rollback"
            || row.Code is "rolled_back" or "rollback_unconfirmed";

        internal static bool Problem(ChangeRecord row) => !row.Success || RolledBack(row) || row.Code == MacResultCodes.Unconfirmed;

        internal static string Result(ChangeRecord row)
        {
            if (row.Code == "rollback_unconfirmed") return "Undo unconfirmed";
            if (row.Code == MacResultCodes.Unconfirmed) return "Unconfirmed";
            if (row.Code == "rolled_back") return "Rolled back";
            if (row.Action == "rollback") return row.Success ? "Rolled back" : "Rollback failed";
            if (!row.Success) return "Failed";
            return row.Code == MacResultCodes.PendingRestart ? "Pending restart" : "Succeeded";
        }

        internal static string Source(string value) => value switch
        {
            "gui" => "You",
            "cli" => "Command line",
            "rule" => "Rules",
            "schedule" => "Schedules",
            "tray" => "Tray",
            "preset" => "Presets",
            _ => value
        };

        internal static string[] Columns(ChangeRecord row) => new[]
        {
            row.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), row.Connection, row.Action, row.Previous ?? "—",
            row.Requested ?? "—", row.Live ?? "—", Result(row), Source(row.Source)
        };

        internal static ChangeRecord[] Apply(IEnumerable<ChangeRecord> history, string? adapter,
            string source, bool problems, string search)
        {
            var query = search.Trim();
            return history.Where(row =>
                (adapter == null || string.Equals(adapter, row.Connection, StringComparison.OrdinalIgnoreCase)) &&
                (source == "Everything" || (source == "Undo" ? row.Action == "undo" : Source(row.Source) == source)) &&
                (!problems || Problem(row)) &&
                (query.Length == 0 || Columns(row).Concat(new[] { row.Source, row.Code, row.Message })
                    .Any(value => value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))).ToArray();
        }

        // The JSON lines have no record IDs. A timestamp alone can identify several changes in one pass.
        internal static bool Same(ChangeRecord a, ChangeRecord b) =>
            a.Time == b.Time && a.ConfigId == b.ConfigId && a.Connection == b.Connection &&
            a.Source == b.Source && a.Action == b.Action && a.Previous == b.Previous &&
            a.Requested == b.Requested && a.Live == b.Live && a.Success == b.Success &&
            a.Code == b.Code && a.Message == b.Message;
    }
}
