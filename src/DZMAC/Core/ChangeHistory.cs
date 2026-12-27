using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Dzmac.Core.Automation;

namespace Dzmac.Core
{
    /// <summary>One MAC address change, restore or rule action as recorded in the history file.</summary>
    internal sealed class ChangeRecord
    {
        public DateTime Time { get; set; } = DateTime.Now;
        public string Source { get; set; } = "gui";
        public string Action { get; set; } = "change";
        public string Connection { get; set; } = string.Empty;
        public string ConfigId { get; set; } = string.Empty;
        public string? Previous { get; set; }
        public string? Requested { get; set; }
        public string? Live { get; set; }
        public bool Success { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        public IDictionary<string, object?> ToDictionary() => new Dictionary<string, object?>
        {
            ["time"] = Time.ToString("o"),
            ["source"] = Source,
            ["action"] = Action,
            ["connection"] = Connection,
            ["configId"] = ConfigId,
            ["previous"] = Previous,
            ["requested"] = Requested,
            ["live"] = Live,
            ["success"] = Success,
            ["code"] = Code,
            ["message"] = Message,
        };

        public static ChangeRecord? FromDictionary(IDictionary<string, object> values)
        {
            string? Text(string key) => values.TryGetValue(key, out var value) ? value as string : null;
            if (!DateTime.TryParse(Text("time"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var time))
            {
                return null;
            }

            return new ChangeRecord
            {
                Time = time,
                Source = Text("source") ?? string.Empty,
                Action = Text("action") ?? string.Empty,
                Connection = Text("connection") ?? string.Empty,
                ConfigId = Text("configId") ?? string.Empty,
                Previous = Text("previous"),
                Requested = Text("requested"),
                Live = Text("live"),
                Success = values.TryGetValue("success", out var success) && success is bool ok && ok,
                Code = Text("code") ?? string.Empty,
                Message = Text("message") ?? string.Empty,
            };
        }
    }

    /// <summary>
    ///     The change history (one JSON object per line) and the "change in progress" marker in
    ///     %ProgramData%\OpenMAC. The marker is written before an adapter is touched and removed afterwards, so a
    ///     marker found at startup means OpenMAC or Windows stopped in the middle of a change.
    /// </summary>
    internal static class ChangeHistory
    {
        private const int MaximumLines = 5000;
        private static readonly object Sync = new object();

        /// <summary>Test seam: the folder that holds history.jsonl and pending-change.json.</summary>
        internal static string Folder { get; set; } = SecureDirectory.MachineFolder;

        public static string HistoryPath => Path.Combine(Folder, "history.jsonl");

        public static string PendingPath => Path.Combine(Folder, "pending-change.json");

        public static void Append(ChangeRecord record)
        {
            try
            {
                lock (Sync)
                {
                    SecureDirectory.Ensure(Folder);
                    var line = new JavaScriptSerializer().Serialize(record.ToDictionary());
                    File.AppendAllText(HistoryPath, line + Environment.NewLine, new UTF8Encoding(false));
                    TrimIfLong();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Diagnostics.Warning("history_write_failed", ex.Message, ("path", HistoryPath));
            }
        }

        /// <summary>The newest records first, at most <paramref name="count"/>.</summary>
        public static IReadOnlyList<ChangeRecord> Read(int count = 200) => ReadAfter(null, count);

        // The newest line seen on the previous poll is a boundary even if the clock has moved.
        internal static IReadOnlyList<ChangeRecord> ReadAfter(ChangeRecord? previous, int count = int.MaxValue)
        {
            try
            {
                if (!File.Exists(HistoryPath))
                {
                    return Array.Empty<ChangeRecord>();
                }

                var serializer = new JavaScriptSerializer();
                return Enumerable.Reverse(File.ReadAllLines(HistoryPath, Encoding.UTF8))
                    .Select(line => TryParse(serializer, line))
                    .Where(record => record is not null)
                    .TakeWhile(record => previous == null || !HistoryFilter.Same(record!, previous))
                    .Take(count)
                    .ToList()!;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Diagnostics.Warning("history_read_failed", ex.Message, ("path", HistoryPath));
                return Array.Empty<ChangeRecord>();
            }
        }

        public static void Clear()
        {
            lock (Sync)
            {
                if (File.Exists(HistoryPath))
                {
                    File.Delete(HistoryPath);
                }
            }
        }

        /// <summary>Marks a change as in progress until the returned object is disposed.</summary>
        public static IDisposable BeginPending(ChangeRecord record)
        {
            try
            {
                SecureDirectory.Ensure(Folder);
                File.WriteAllText(PendingPath, new JavaScriptSerializer().Serialize(record.ToDictionary()), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Diagnostics.Warning("pending_change_write_failed", ex.Message, ("path", PendingPath));
            }

            return new PendingMarker();
        }

        /// <summary>A change that was interrupted (marker left behind), removing the marker; null when there is none.</summary>
        public static ChangeRecord? TakeInterruptedChange()
        {
            try
            {
                if (!File.Exists(PendingPath))
                {
                    return null;
                }

                // The CLI or agent may still be changing this adapter as the desktop opens.
                // Only consume a marker once the writer has released its machine-wide lock.
                using var gate = OperationLock.Acquire(TimeSpan.Zero, requireLock: true);
                if (gate == null || !File.Exists(PendingPath)) return null;

                var record = TryParse(new JavaScriptSerializer(), File.ReadAllText(PendingPath, Encoding.UTF8));
                File.Delete(PendingPath);
                return record;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Diagnostics.Warning("pending_change_read_failed", ex.Message, ("path", PendingPath));
                return null;
            }
        }

        private static ChangeRecord? TryParse(JavaScriptSerializer serializer, string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return null;
            }

            try
            {
                return serializer.DeserializeObject(line) is IDictionary<string, object> values ? ChangeRecord.FromDictionary(values) : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static void TrimIfLong()
        {
            var info = new FileInfo(HistoryPath);
            if (info.Length < 2_000_000)
            {
                return;
            }

            var lines = File.ReadAllLines(HistoryPath, Encoding.UTF8);
            if (lines.Length > MaximumLines)
            {
                File.WriteAllLines(HistoryPath, lines.Skip(lines.Length - MaximumLines), new UTF8Encoding(false));
            }
        }

        private sealed class PendingMarker : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                try
                {
                    if (File.Exists(PendingPath))
                    {
                        File.Delete(PendingPath);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    Diagnostics.Warning("pending_change_clear_failed", ex.Message, ("path", PendingPath));
                }
            }
        }
    }
}
