using System;
using System.Collections.Generic;
using System.Linq;

namespace Dzmac.Core.Automation
{
    internal sealed class AgentNotifier
    {
        private readonly Queue<DateTime> _sent = new Queue<DateTime>();
        private readonly List<ChangeRecord> _atCursor = new List<ChangeRecord>();
        private DateTime _cursorUtc;
        private ChangeRecord? _lastExtra;
        private int _extra;

        internal AgentNotifier(DateTime startedUtc) => _cursorUtc = startedUtc;

        internal bool ExternalChange { get; private set; }

        // History is newest first. Consume even muted records so a preference change cannot replay them.
        internal List<(ChangeRecord Record, string Text)> Collect(IEnumerable<ChangeRecord> history,
            NotificationLevel level, DateTime nowUtc, Func<ChangeRecord, string?>? ruleName = null)
        {
            ExternalChange = false;
            var result = new List<(ChangeRecord, string)>();
            while (_sent.Count > 0 && nowUtc - _sent.Peek() >= TimeSpan.FromMinutes(1)) _sent.Dequeue();
            if (level == NotificationLevel.Off) ClearPending();
            if (_lastExtra != null && _sent.Count < 3)
            {
                result.Add((_lastExtra, $"{_extra} more {(_extra == 1 ? "change" : "changes")}. Open Change history."));
                _sent.Enqueue(nowUtc);
                ClearPending();
            }

            foreach (var row in history.Reverse())
            {
                var time = row.Time.ToUniversalTime();
                if (time < _cursorUtc || time == _cursorUtc && (_atCursor.Count == 0 ||
                    _atCursor.Any(previous => HistoryFilter.Same(previous, row)))) continue;
                if (time > _cursorUtc)
                {
                    _atCursor.Clear();
                    _cursorUtc = time;
                }
                _atCursor.Add(row);

                if (row.Source is "gui" or "tray") continue;
                ExternalChange = true;
                if (level == NotificationLevel.Off) continue;
                if (!HistoryFilter.Problem(row) && (level != NotificationLevel.All || row.Source is not ("rule" or "schedule")))
                    continue;

                if (_sent.Count == 3)
                {
                    _lastExtra = row;
                    _extra++;
                    continue;
                }

                result.Add((row, Describe(row, row.Source == "rule" ? ruleName?.Invoke(row) : null)));
                _sent.Enqueue(nowUtc);
            }
            return result;
        }

        internal void ClearPending()
        {
            _lastExtra = null;
            _extra = 0;
        }

        internal static string Describe(ChangeRecord row, string? ruleName = null)
        {
            var name = string.IsNullOrWhiteSpace(row.Connection) ? "The adapter" : row.Connection;
            if (HistoryFilter.RolledBack(row))
            {
                if (row.Code == "rollback_unconfirmed" || row.Code == MacResultCodes.Unconfirmed ||
                    !row.Success && row.Code != "rolled_back")
                    return $"OpenMAC couldn't confirm the previous address on {name}. Check the connection and open Change history.";
                return row.Source is "rule" or "schedule"
                    ? $"OpenMAC put {name} back on its previous address because the connection stopped working."
                    : $"OpenMAC restored the previous address on {name}.";
            }
            if (row.Code == MacResultCodes.Unconfirmed)
                return $"OpenMAC couldn't confirm the address on {name}. Check the connection.";
            if (!row.Success)
            {
                return row.Code switch
                {
                    MacResultCodes.HardwareLocked or MacResultCodes.NotApplied
                        when row.Message.IndexOf("Windows random", StringComparison.OrdinalIgnoreCase) >= 0 =>
                        $"{name} didn't keep the address. Windows is choosing random addresses for this adapter.",
                    MacResultCodes.HardwareLocked when row.Message.Contains("'02'") =>
                        $"{name} refused the address. Try one that starts with 02.",
                    MacResultCodes.HardwareLocked => $"{name} refused the address. The device blocks address changes.",
                    MacResultCodes.NotApplied => $"{name} refused the address. Its driver kept a different address. Try one that starts with 02.",
                    MacResultCodes.AccessDenied => $"Windows blocked the address change on {name}. Run OpenMAC as an administrator.",
                    MacResultCodes.Timeout or MacResultCodes.StateChangeFailed =>
                        $"{name} didn't restart in time. Check the connection and try again.",
                    MacResultCodes.NotFound => $"{name} was disconnected before its address could change.",
                    _ => $"OpenMAC couldn't change the address on {name}. Open Change history for details."
                };
            }
            if (row.Code == MacResultCodes.PendingRestart) return $"{name} will use its new address after it restarts.";
            if (row.Action == "restore") return $"{name} is using its original address again.";
            if (row.Action == "random" || row.Source == "schedule") return $"{name} has a new random address.";
            return ruleName == null ? $"{name} now uses the address set by its rule." : $"{name} now uses its {ruleName} address.";
        }
    }
}
