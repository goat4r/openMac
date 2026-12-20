using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests;

[TestClass]
[DoNotParallelize]
public class UndoPlannerTests
{
    private const string Id = "{11111111-1111-1111-1111-111111111111}";
    private const string Original = "00-11-22-33-44-55";
    private const string Previous = "02-AB-CD-EF-00-01";
    private const string Current = "02-AB-CD-EF-00-02";

    private static DesktopAdapter Adapter(string current = Current) => new DesktopAdapter
    {
        Id = Guid.Parse(Id), Name = "Wi-Fi", Kind = AdapterKind.WiFi, Physical = true, Enabled = true,
        Current = new MacAddress(current), Original = new MacAddress(Original),
        Configured = current == Original ? null : new MacAddress(current)
    };

    private static ChangeRecord Row(string? previous = Previous, string current = Current, string action = "change") =>
        new ChangeRecord
        {
            ConfigId = Id, Connection = "Wi-Fi", Previous = previous, Requested = current, Live = current,
            Success = true, Code = MacResultCodes.Ok, Action = action
        };

    private static AddressPlan Plan(ChangeRecord row) => UndoPlanner.Plan(new[] { row }, new[] { Adapter() }, false).Plan!;

    [TestMethod]
    public void EmptyFailedAndUnrelatedHistoryAreNotUndoable()
    {
        var failed = Row();
        failed.Success = false;
        var other = Row(action: "inspect");
        Assert.IsNull(UndoPlanner.Latest(Array.Empty<ChangeRecord>()));
        Assert.IsNull(UndoPlanner.Plan(new[] { failed, other }, new[] { Adapter() }, false).Plan);
        var success = Row();
        var recent = UndoPlanner.Plan(new[] { failed, other, success, Row(Original) }, new[] { Adapter() }, false);
        Assert.AreSame(success, recent.Plan!.Undoing);
        Assert.IsNull(recent.Reason);
    }

    [TestMethod]
    public void UndoMatchesGuidAndLiveAddressEvenAfterRenameOrPrefixRetry()
    {
        var row = Row("02:ab:cd:ef:00:01");
        row.Connection = "Old name";
        row.ConfigId = Guid.Parse(Id).ToString();
        row.Requested = "06-AB-CD-EF-00-02";
        var plan = Plan(row);
        Assert.IsFalse(plan.Restore);
        Assert.AreEqual("undo", plan.Action);
        Assert.AreEqual(new MacAddress(Previous), plan.Target);
        StringAssert.Contains(plan.Question, "Put Wi-Fi back to " + Previous + "?");
        StringAssert.Contains(plan.Question, Current);
    }

    [TestMethod]
    public void MissingPreviousOrFactoryTargetRemovesTheOverride()
    {
        foreach (var previous in new[] { Original, "001122334455", null, "" })
        {
            var plan = Plan(Row(previous));
            Assert.IsTrue(plan.Restore);
            Assert.AreEqual(new MacAddress(Original), plan.Target);
            StringAssert.Contains(plan.Question, "original address");
        }
        var adapter = Adapter();
        adapter.Original = null;
        Assert.IsNull(UndoPlanner.Plan(new[] { Row(null) }, new[] { adapter }, false).Plan);
        Assert.IsNull(Plan(Row("not an address")));
        Assert.IsNull(Plan(Row("000000000000")));
    }

    [TestMethod]
    public void UndoOfRestoreSetsThePreviousOverride()
    {
        var restore = Row(Previous, Original, "restore");
        var plan = UndoPlanner.Plan(new[] { restore }, new[] { Adapter(Original) }, false).Plan!;
        Assert.IsFalse(plan.Restore);
        Assert.AreEqual(new MacAddress(Previous), plan.Target);
    }

    [TestMethod]
    public void SuccessiveUndosUnwindChangesWithoutToggling()
    {
        var first = Row(Original, Previous, "preset");
        var second = Row(Previous, Current, "random");
        var undo = Row(Current, Previous, "undo");
        var plan = UndoPlanner.Plan(new[] { undo, second, first }, new[] { Adapter(Previous) }, false).Plan!;
        Assert.AreSame(first, plan.Undoing);
        Assert.IsTrue(plan.Restore);
        var older = new[] { Row(Previous, Original, "undo"), undo, second, first };
        Assert.IsNull(UndoPlanner.Latest(older));
        undo.Success = false;
        Assert.AreSame(second, UndoPlanner.Latest(new[] { undo, second, first }));
    }

    [TestMethod]
    public void RolledBackChangesAndRolledBackUndosCancelOnlyTheirOwnOperation()
    {
        var earlier = Row(Original, Previous);
        var change = Row();
        var undo = Row(Current, Previous, "undo");
        var rollback = Row(Current, Previous, "rollback");
        Assert.AreSame(earlier, UndoPlanner.Latest(new[] { rollback, change, earlier }));
        Assert.AreSame(change, UndoPlanner.Latest(new[] { Row(Previous, Current, "rollback"), undo, change, earlier }));
        var other = Row();
        other.ConfigId = Guid.NewGuid().ToString();
        Assert.AreSame(other, UndoPlanner.Latest(new[] { rollback, other, change }));
    }

    [TestMethod]
    public void MissingDisabledBusyInspectionOnlyOrUnsupportedAdaptersAreRefused()
    {
        var row = Row();
        var adapter = Adapter();
        string? Reason(bool busy = false)
        {
            var result = UndoPlanner.Plan(new[] { row, Row() }, new[] { adapter }, busy);
            Assert.IsNull(result.Plan);
            return result.Reason;
        }
        Assert.AreEqual(UndoPlanner.Busy, Reason(true));
        Assert.AreEqual(UndoPlanner.Missing, UndoPlanner.Plan(new[] { row }, Array.Empty<DesktopAdapter>(), false).Reason);
        row.ConfigId = Guid.NewGuid().ToString();
        Assert.AreEqual(UndoPlanner.Missing, Reason());
        row.ConfigId = "broken";
        Assert.AreEqual(UndoPlanner.Missing, Reason());
        row.ConfigId = Id;
        adapter.Enabled = false;
        StringAssert.Contains(Reason()!, "Enable");
        adapter.Enabled = true;
        adapter.InspectionOnly = true;
        StringAssert.Contains(Reason()!, "can't change");
        adapter.InspectionOnly = false;
        adapter.Support = MacChangeSupport.Unsupported;
        Assert.IsNotNull(Reason());
        adapter.Support = MacChangeSupport.Unknown;
        adapter.Current = null;
        Assert.IsNotNull(Reason());
        adapter.Current = NetworkAdapter.UnknownMacAddress;
        Assert.IsNotNull(Reason());
    }

    [TestMethod]
    public void ChangedOrUnverifiableLiveAddressNeverFallsThroughToAnOlderChange()
    {
        var row = Row();
        var stale = UndoPlanner.Plan(new[] { row }, new[] { Adapter() }, false, _ => false);
        Assert.IsNull(stale.Plan);
        Assert.AreEqual(UndoPlanner.Changed, stale.Reason);
        row.Live = Previous;
        var blocked = UndoPlanner.Plan(new[] { row, Row() }, new[] { Adapter() }, false);
        Assert.IsNull(blocked.Plan);
        StringAssert.Contains(blocked.Reason!, "Change history");
        row.Live = null;
        Assert.IsNotNull(Plan(row));
        row.Code = MacResultCodes.Unconfirmed;
        Assert.IsNull(Plan(row));
        row.Code = MacResultCodes.PendingRestart;
        Assert.IsNull(Plan(row));
        row.Requested = null;
        row.Code = MacResultCodes.Ok;
        Assert.IsNull(Plan(row));
    }

    [TestMethod]
    public void ConfirmationCannotAuthorizeAnotherDeviceAddressSettingOrNewerChange()
    {
        var row = Row();
        var plan = Plan(row);
        var history = new[] { row };
        Assert.IsNull(plan.Validate(Adapter(), history));
        Assert.AreEqual(UndoPlanner.Missing, plan.Validate(null, history));
        Assert.AreEqual(UndoPlanner.Changed, plan.Validate(Adapter(Previous), history));
        var now = Adapter();
        now.Configured = null;
        Assert.AreEqual(UndoPlanner.Changed, plan.Validate(now, history));
        now = Adapter();
        now.Original = new MacAddress(Previous);
        Assert.AreEqual(UndoPlanner.Changed, plan.Validate(now, history));
        now = Adapter();
        now.Name = "Other";
        Assert.AreEqual(UndoPlanner.Missing, plan.Validate(now, history));
        now = Adapter();
        now.Id = Guid.NewGuid();
        Assert.AreEqual(UndoPlanner.Missing, plan.Validate(now, history));
        now = Adapter();
        now.Enabled = false;
        Assert.IsNotNull(plan.Validate(now, history));
        StringAssert.Contains(plan.Validate(Adapter(), new[] { Row(Original), row })!, "Change history");
        Assert.IsNotNull(plan.Validate(Adapter(), Array.Empty<ChangeRecord>()));
    }

    [TestMethod]
    public void ReuseRequiresSuccessfulRowValidRequestAndAvailableAdapter()
    {
        var row = Row();
        var adapter = Adapter(Previous);
        AddressPlan? Reuse() => UndoPlanner.Reuse(row, new[] { adapter });
        Assert.IsNull(UndoPlanner.Reuse(row, Array.Empty<DesktopAdapter>()));
        var plan = Reuse()!;
        Assert.AreEqual(new MacAddress(Current), plan.Target);
        Assert.IsFalse(plan.Restore);
        StringAssert.Contains(plan.Question, Current);
        Assert.IsNull(plan.Validate(Adapter(Previous), Array.Empty<ChangeRecord>()));
        Assert.AreEqual(UndoPlanner.Changed, plan.Validate(Adapter(), Array.Empty<ChangeRecord>()));
        adapter.InspectionOnly = true;
        Assert.IsNull(Reuse());
        adapter.InspectionOnly = false;
        row.Success = false;
        Assert.IsNull(Reuse());
        row.Success = true;
        foreach (var value in new[] { null, "", "invalid", "000000000000" })
        {
            row.Requested = value;
            Assert.IsNull(Reuse());
        }
        row.Requested = Original;
        Assert.IsTrue(Reuse()!.Restore);
    }

    [TestMethod]
    public void ResultBoxExplainsDriverRefusalsAndKeepsSpecificSafetyMessages()
    {
        var error = DesktopAddressChange.Failure(MacResultCodes.HardwareLocked, "Use '02'. (ERR_HW_LOCKED)");
        var message = DesktopAddressChange.ResultText(Adapter(), error);
        StringAssert.Contains(message, "starts with 02");
        Assert.IsFalse(message.Contains("ERR_"));
        var stale = DesktopAddressChange.Failure(MacResultCodes.InvalidInput, UndoPlanner.Changed);
        Assert.AreEqual(UndoPlanner.Changed, DesktopAddressChange.ResultText(Adapter(), stale));
        var success = new MacOperationResult { Success = true, Message = "Done" };
        Assert.AreEqual("Done", DesktopAddressChange.ResultText(Adapter(), success));
    }

    [TestMethod]
    public void ResultLookupChecksSourceAdapterTargetAndPrevious()
    {
        var plan = Plan(Row());
        var result = Row(Current, Previous, "undo");
        result.Source = "tray";
        var wrong = Row(Current, Previous, "undo");
        wrong.Source = "tray";
        wrong.ConfigId = Guid.NewGuid().ToString();
        var rows = new[] { wrong, Row(Current, Previous, "undo"), result };
        Assert.AreSame(result, UndoPlanner.FindResult(plan, "tray", rows));
        result.Requested = Original;
        Assert.IsNull(UndoPlanner.FindResult(plan, "tray", rows));
        result.Requested = Previous;
        result.Previous = null;
        Assert.IsNull(UndoPlanner.FindResult(plan, "tray", rows));
    }

    [DataTestMethod]
    [DataRow(false, true, true, false, "ok")]
    [DataRow(true, true, true, true, "ok")]
    [DataRow(true, false, true, true, "rolled_back")]
    [DataRow(true, false, false, true, "rollback_unconfirmed")]
    [DataRow(true, true, true, false, "failed")]
    public void OriginalAddressRecoveryUsesThePreferenceAndLogsOneUndo(bool protect, bool keep, bool recovered,
        bool asked, string expected)
    {
        var old = ChangeHistory.Folder;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            ChangeHistory.Folder = folder.FullName;
            var prompts = 0;
            var rollbacks = 0;
            var checks = 0;
            var pending = false;
            var result = DesktopAddressChange.Restore(Plan(Row(Original)), "tray", protect,
                seconds => { prompts++; Assert.AreEqual(30, seconds); return keep; }, () => { checks++; return true; },
                () =>
                {
                    pending = File.Exists(ChangeHistory.PendingPath);
                    if (expected == "failed") throw new IOException("test failure");
                    return new MacOperationResult { Success = true, Live = new MacAddress(Original), Message = "Done" };
                },
                previous =>
                {
                    rollbacks++;
                    Assert.AreEqual(new MacAddress(Current), previous);
                    return new MacOperationResult { Success = recovered, Live = recovered ? previous : null };
                });
            Assert.AreEqual(expected, result.Code);
            Assert.AreEqual(protect ? 1 : 0, checks);
            Assert.AreEqual(asked ? 1 : 0, prompts);
            Assert.AreEqual(keep ? 0 : 1, rollbacks);
            Assert.IsTrue(pending);
            Assert.IsFalse(File.Exists(ChangeHistory.PendingPath));
            var saved = ChangeHistory.Read().Single();
            Assert.AreEqual("undo", saved.Action);
            Assert.AreEqual("tray", saved.Source);
            Assert.AreEqual(Id, saved.ConfigId);
            Assert.AreEqual(Current, saved.Previous);
            Assert.AreEqual(Original, saved.Requested);
            Assert.AreEqual(expected != "failed", saved.Success);
        }
        finally
        {
            ChangeHistory.Folder = old;
            folder.Delete(true);
        }
    }
}
