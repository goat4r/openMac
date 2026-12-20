using System;
using System.Collections.Generic;
using System.Linq;

namespace Dzmac.Core
{
    internal sealed class DesktopAdapter
    {
        internal Guid Id { get; set; }
        internal string Name { get; set; } = string.Empty;
        internal MacAddress? Current { get; set; }
        internal MacAddress? Original { get; set; }
        internal MacAddress? Configured { get; set; }
        internal bool Enabled { get; set; }
        internal bool InspectionOnly { get; set; }
        internal bool Physical { get; set; }
        internal AdapterKind Kind { get; set; }
        internal MacChangeSupport Support { get; set; }

        internal string Address => Current?.ToString(MacAddress.MacDelimiter.Dash) ?? "Unavailable";
        internal bool CanRandomize => Physical && Refusal == null && Kind != AdapterKind.Virtual;

        internal string? Refusal
        {
            get
            {
                if (Id == Guid.Empty) return UndoPlanner.Missing;
                if (!Enabled) return $"Enable {Name} first.";
                if (InspectionOnly || Support == MacChangeSupport.Unsupported)
                    return $"OpenMAC can't change the address on {Name}.";
                if (Current is null || Current.Equals(NetworkAdapter.UnknownMacAddress))
                    return $"The address on {Name} is unavailable. Refresh the adapter list and try again.";
                return null;
            }
        }

        internal static DesktopAdapter Read(NetworkAdapter adapter, bool enabled, MacAddress? current, AdapterCapability? capability = null)
        {
            Guid.TryParse(adapter.ConfigId, out var id);
            var observed = AdapterCapabilities.Evaluate(AdapterCapabilities.FromInterface(adapter.TrafficInterface));
            return new DesktopAdapter
            {
                Id = id, Name = adapter.Name, Current = current, Original = adapter.OriginalMacAddress,
                Configured = adapter.ActiveMacAddress, Physical = adapter.IsPhysicalAdapter,
                Enabled = enabled && !adapter.IsDisabledDevice, InspectionOnly = !adapter.CanConfigure,
                Kind = capability == null || capability.Kind == AdapterKind.Other ? observed.Kind : capability.Kind,
                Support = observed.Support == MacChangeSupport.Unsupported ? observed.Support : capability?.Support ?? observed.Support
            };
        }

        internal bool CheckCurrent(Func<DesktopAdapter, bool> check)
        {
            try { return check(this); }
            catch (Exception ex)
            {
                Diagnostics.Warning("desktop_adapter_check_failed", null, ("adapter", Name), ("exception", ex.GetType().Name));
                return false;
            }
        }
    }

    internal sealed class AddressPlan
    {
        internal DesktopAdapter Adapter { get; }
        internal MacAddress Target { get; }
        internal string Action { get; }
        internal bool Restore { get; }
        internal ChangeRecord? Undoing { get; }

        internal AddressPlan(DesktopAdapter adapter, MacAddress target, string action, bool restore = false, ChangeRecord? undoing = null)
        {
            Adapter = adapter;
            Target = target;
            Action = action;
            Restore = restore;
            Undoing = undoing;
        }

        internal string Question
        {
            get
            {
                var address = Target.ToString(MacAddress.MacDelimiter.Dash);
                var question = Action == "undo"
                    ? $"Put {Adapter.Name} back to {(Restore ? "its original address " : "")}{address}?"
                    : $"Use {address} on {Adapter.Name} again?";
                return $"{question}\r\n\r\nCurrent address: {Adapter.Address}. The connection will restart.";
            }
        }

        internal string? Validate(DesktopAdapter? now, IEnumerable<ChangeRecord> history)
        {
            if (now == null || now.Id != Adapter.Id || now.Name != Adapter.Name) return UndoPlanner.Missing;
            if (now.Refusal is { } reason) return reason;
            if (!Equals(now.Current, Adapter.Current) || !Equals(now.Configured, Adapter.Configured) ||
                !Equals(now.Original, Adapter.Original) || Action == "random" && (!now.CanRandomize ||
                    (now.Kind == AdapterKind.WiFi) != (Adapter.Kind == AdapterKind.WiFi)))
                return UndoPlanner.Changed;
            if (Undoing != null && (UndoPlanner.Latest(history) is not { } last || !HistoryFilter.Same(last, Undoing)))
                return "Another change was recorded. Open Change history and try again.";
            return null;
        }
    }

    internal static class UndoPlanner
    {
        internal const string Busy = "Another operation is running. Try again when it finishes.";
        internal const string Missing = "That adapter is no longer available. Refresh the adapter list.";
        internal const string Changed = "The adapter address has changed since then. Open Change history to review it.";

        // Each successful undo or recovery consumes one change on that same adapter.
        // Walking newest first also works when the oldest part of the log has been trimmed.
        internal static ChangeRecord? Latest(IEnumerable<ChangeRecord> history)
        {
            var undone = new Dictionary<Guid, int>();
            var rolledBack = new HashSet<Guid>();
            foreach (var row in history)
            {
                if (!row.Success) continue;
                Guid.TryParse(row.ConfigId, out var id);
                if (row.Action == "rollback")
                {
                    rolledBack.Add(id);
                    continue;
                }
                if (row.Action is not ("change" or "restore" or "random" or "preset" or "undo")) continue;
                if (rolledBack.Remove(id)) continue;
                undone.TryGetValue(id, out var skip);
                if (row.Action == "undo")
                {
                    undone[id] = skip + 1;
                    continue;
                }
                if (skip == 0) return row;
                undone[id] = skip - 1;
            }
            return null;
        }

        internal static DesktopAdapter? Find(ChangeRecord row, IEnumerable<DesktopAdapter> adapters) =>
            Guid.TryParse(row.ConfigId, out var id) && id != Guid.Empty ? adapters.FirstOrDefault(a => a.Id == id) : null;

        internal static (AddressPlan? Plan, string? Reason) Plan(IEnumerable<ChangeRecord> history,
            IEnumerable<DesktopAdapter> adapters, bool busy, Func<DesktopAdapter, bool>? stillCurrent = null)
        {
            if (busy) return (null, Busy);
            var row = Latest(history);
            if (row == null) return (null, "There is no change to undo.");
            var adapter = Find(row, adapters);
            if (adapter == null) return (null, Missing);
            if (adapter.Refusal is { } reason) return (null, reason);

            var expected = NetworkAdapter.ParseStoredAddress(row.Live ?? row.Requested);
            if (row.Code is "pending_restart" or "unconfirmed" && row.Live == null)
                return (null, "OpenMAC couldn't confirm the last address. Open Change history to review it.");
            if (expected is null || !Equals(expected, adapter.Current) || stillCurrent != null && !adapter.CheckCurrent(stillCurrent))
                return (null, Changed);
            var previous = NetworkAdapter.ParseStoredAddress(row.Previous);
            var restore = string.IsNullOrWhiteSpace(row.Previous) || previous is not null && Equals(previous, adapter.Original);
            var target = restore ? adapter.Original : previous;
            if (target is null || target.Equals(NetworkAdapter.UnknownMacAddress))
                return (null, "The previous address is unavailable. Open Change history to review it.");
            return (new AddressPlan(adapter, target, "undo", restore, row), null);
        }

        internal static ChangeRecord? FindResult(AddressPlan plan, string source, IEnumerable<ChangeRecord> history) =>
            history.FirstOrDefault(row => row.Success && row.Source == source && row.Action == plan.Action &&
                Guid.TryParse(row.ConfigId, out var id) && id == plan.Adapter.Id &&
                Equals(plan.Target, NetworkAdapter.ParseStoredAddress(row.Requested)) &&
                Equals(plan.Adapter.Current, NetworkAdapter.ParseStoredAddress(row.Previous)));

        internal static AddressPlan? Reuse(ChangeRecord row, IEnumerable<DesktopAdapter> adapters)
        {
            if (!row.Success || NetworkAdapter.ParseStoredAddress(row.Requested) is not { } requested ||
                requested.Equals(NetworkAdapter.UnknownMacAddress)) return null;
            var adapter = Find(row, adapters);
            return adapter != null && adapter.Refusal == null
                ? new AddressPlan(adapter, requested, "change", Equals(requested, adapter.Original)) : null;
        }
    }
}
