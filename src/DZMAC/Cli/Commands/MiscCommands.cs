using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dzmac.Core;

namespace Dzmac.Cli.Commands
{
    /// <summary>history, version.</summary>
    internal static class MiscCommands
    {
        public static int History(CliContext context)
        {
            if (string.Equals(context.Args.OptionalPositional(0), "clear", System.StringComparison.OrdinalIgnoreCase))
            {
                if (context.DryRun) return ManagementCommands.Preview(context, "Clear the change history");
                if (!context.Args.Yes) throw new UsageException("Use --yes to confirm clearing history.");
                context.RequireAdministrator("Clearing the change history");
                ChangeHistory.Clear();
                context.Result(CliContext.Ok("ok", "The change history was cleared."), "The change history was cleared.");
                return ExitCodes.Success;
            }

            var count = context.Args.GetInt("count", 20, 1, 5000);
            var filter = context.Args.OptionalPositional(0);
            var records = ChangeHistory.Read(5000)
                .Where(r => filter is null || string.Equals(r.Connection, filter, System.StringComparison.OrdinalIgnoreCase))
                .Take(count)
                .ToList();
            var json = CliContext.Ok();
            json["entries"] = records.Select(r => r.ToDictionary()).ToList();
            var lines = new List<string>();
            if (records.Count == 0)
            {
                lines.Add("No MAC address changes have been recorded yet.");
            }

            lines.AddRange(records.Select(r => string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm}  {1,-7} {2,-8} {3,-20} {4} -> {5}  {6}",
                r.Time, r.Source, r.Action, r.Connection, r.Previous ?? "?", r.Live ?? r.Requested ?? "?", r.Success ? "ok" : "FAILED: " + r.Message)));
            context.Result(json, lines.ToArray());
            return ExitCodes.Success;
        }

        public static int Version(CliContext context)
        {
            var json = CliContext.Ok();
            json["version"] = AppIdentity.VersionText;
            json["repository"] = AppIdentity.RepositoryUrl;
            context.Result(json, $"OpenMAC {AppIdentity.VersionText} ({AppIdentity.RepositoryUrl})");
            return ExitCodes.Success;
        }
    }
}
