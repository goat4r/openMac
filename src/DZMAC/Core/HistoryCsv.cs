using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Dzmac.Core
{
    internal static class HistoryCsv
    {
        internal static void Write(Stream output, IEnumerable<ChangeRecord> rows)
        {
            using var writer = new StreamWriter(output, new UTF8Encoding(true), 4096, leaveOpen: true) { NewLine = "\r\n" };
            writer.WriteLine("time,connection,action,source,previous,requested,live,success,code,message");
            foreach (var row in rows)
            {
                writer.WriteLine(string.Join(",", new[]
                {
                    row.Time.ToString("o", CultureInfo.InvariantCulture), row.Connection, row.Action, row.Source,
                    row.Previous, row.Requested, row.Live, row.Success ? "true" : "false", row.Code, row.Message
                }.Select(Cell)));
            }
        }

        private static string Cell(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if ("=+-@\t\r".IndexOf(value![0]) >= 0) value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
