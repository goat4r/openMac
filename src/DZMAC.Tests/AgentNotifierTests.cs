using System.Windows.Forms;
using Dzmac.Core;
using Dzmac.Core.Automation;
using Dzmac.Forms;

namespace Dzmac.Tests;

[TestClass]
public class AgentNotifierTests : WinFormsTest
{
    private static readonly DateTime Start = new DateTime(2026, 3, 1, 11, 0, 0, DateTimeKind.Utc);

    private static ChangeRecord Record(int seconds = 1, string source = "rule", bool success = true) =>
        new ChangeRecord
        {
            Time = Start.AddSeconds(seconds), Connection = "Wi-Fi", Source = source, Success = success,
            Code = success ? "ok" : MacResultCodes.Failed
        };

    [TestMethod]
    public void MissingLegacyAndDamagedPreferencesDefaultToErrorsOnly()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            Assert.AreEqual(NotificationLevel.ErrorsOnly, DesktopPreferences.Read(path).Notifications);
            foreach (var suffix in new[] { "", "\r\nTrue", "\r\nTrue\r\ninvalid", "\r\nTrue\r\n42" })
            {
                File.WriteAllText(path + ".options", "False\r\nFalse" + suffix);
                var prefs = DesktopPreferences.Read(path);
                Assert.AreEqual(NotificationLevel.ErrorsOnly, prefs.Notifications);
                Assert.IsFalse(prefs.AllAdapters);
                Assert.IsFalse(prefs.CheckConnection);
                Assert.AreEqual(suffix.Length != 0, prefs.DarkMode);
            }
            foreach (NotificationLevel level in Enum.GetValues(typeof(NotificationLevel)))
            {
                var prefs = DesktopPreferences.Read(path);
                prefs.Notifications = level;
                prefs.Save(path);
                var saved = DesktopPreferences.Read(path);
                Assert.AreEqual(level, saved.Notifications);
                Assert.IsTrue(saved.DarkMode);
                Assert.IsFalse(saved.AllAdapters);
                Assert.IsFalse(saved.CheckConnection);
            }
            Assert.IsFalse(File.Exists(path));
        }
        finally { File.Delete(path + ".options"); }
    }

    [STATestMethod]
    public void OptionsMenuSelectsExactlyOneLevelAndSavesOnlyChanges()
    {
        var saved = new List<NotificationLevel>();
        using var menu = MainForm.NotificationOptions(NotificationLevel.ErrorsOnly, saved.Add);
        var items = menu.MenuItems.Cast<MenuItem>().ToArray();
        CollectionAssert.AreEqual(new[] { "Off", "Errors only", "All" }, items.Select(i => i.Text).ToArray());
        Assert.AreEqual("Errors only", items.Single(i => i.Checked).Text);
        items[2].PerformClick();
        items[2].PerformClick();
        items[0].PerformClick();
        Assert.AreSame(items[0], items.Single(i => i.Checked));
        CollectionAssert.AreEqual(new[] { NotificationLevel.All, NotificationLevel.Off }, saved);
    }

    [TestMethod]
    [DoNotParallelize]
    public void FileBoundarySkipsPreExistingHistoryAndSurvivesClearAndPartialLines()
    {
        var oldFolder = ChangeHistory.Folder;
        var temporary = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            ChangeHistory.Folder = temporary.FullName;
            Assert.AreEqual(0, ChangeHistory.ReadAfter(null).Count);
            ChangeHistory.Append(Record(9999));
            var boundary = ChangeHistory.Read(1).Single();
            Assert.AreEqual(0, ChangeHistory.ReadAfter(boundary).Count);
            ChangeHistory.Append(Record(2));
            ChangeHistory.Append(Record(3));
            File.AppendAllText(ChangeHistory.HistoryPath, "{");
            var added = ChangeHistory.ReadAfter(boundary);
            Assert.AreEqual(2, added.Count);
            Assert.AreEqual(Start.AddSeconds(3), added[0].Time.ToUniversalTime());
            Assert.AreEqual(0, ChangeHistory.ReadAfter(added[0]).Count);
            ChangeHistory.Clear();
            ChangeHistory.Append(Record(4));
            Assert.AreEqual(Start.AddSeconds(4), ChangeHistory.ReadAfter(added[0]).Single().Time.ToUniversalTime());
        }
        finally
        {
            ChangeHistory.Folder = oldFolder;
            temporary.Delete(true);
        }
    }

    [TestMethod]
    public void NeverReplaysOldMutedOrRepeatedRowsAndKeepsDistinctTies()
    {
        var notifier = new AgentNotifier(Start);
        var old = new[] { Record(0), Record(-1, "cli", false) };
        Assert.AreEqual(0, notifier.Collect(old, NotificationLevel.All, Start).Count);
        Assert.AreEqual(0, notifier.Collect(new[] { Record() }, NotificationLevel.Off, Start.AddSeconds(1)).Count);
        Assert.IsTrue(notifier.ExternalChange);
        var newer = Record(1, "schedule");
        var snapshot = new[] { newer, Record(), Record(0) };
        var result = notifier.Collect(snapshot, NotificationLevel.All, Start.AddSeconds(2));
        Assert.AreSame(newer, result.Single().Record);
        Assert.AreEqual(0, notifier.Collect(snapshot, NotificationLevel.All, Start.AddMinutes(2)).Count);
        Assert.IsFalse(notifier.ExternalChange);
    }

    [TestMethod]
    public void WindowResultsAndUnrelatedSuccessesAreSilentAtEveryLevel()
    {
        var records = new[] { Record(6, "gui", false), Record(5, "tray", false), Record(4, "gui"), Record(3, "tray"),
            Record(2, "preset"), Record(1, "cli") };
        records[1].Action = "rollback";
        foreach (NotificationLevel level in Enum.GetValues(typeof(NotificationLevel)))
            Assert.AreEqual(0, new AgentNotifier(Start).Collect(records, level, Start.AddMinutes(1)).Count);
    }

    [TestMethod]
    public void ErrorsOnlyCoversFailuresAndSuccessfulRollbacksFromOutsideTheWindow()
    {
        var notifier = new AgentNotifier(Start);
        var rollback = Record(4);
        rollback.Action = "rollback";
        var rows = new[] { rollback, Record(3, "cli", false), Record(2, "preset", false), Record(1, "schedule") };
        var results = notifier.Collect(rows, NotificationLevel.ErrorsOnly, Start.AddSeconds(5));
        CollectionAssert.AreEqual(new[] { rows[2], rows[1], rollback }, results.Select(r => r.Record).ToArray());
        StringAssert.Contains(results.Last().Text, "connection stopped working");
        Assert.AreEqual(0, notifier.Collect(rows, NotificationLevel.All, Start.AddMinutes(2)).Count);
    }

    [TestMethod]
    public void AllNamesRulesAndDescribesScheduledRandomAndOriginalAddresses()
    {
        var restore = Record(3);
        restore.Action = "restore";
        var records = new[] { restore, Record(2, "schedule"), Record() };
        var results = new AgentNotifier(Start).Collect(records, NotificationLevel.All, Start.AddSeconds(4), _ => "Home Net");
        Assert.AreEqual("Wi-Fi now uses its Home Net address.", results[0].Text);
        Assert.AreEqual("Wi-Fi has a new random address.", results[1].Text);
        StringAssert.Contains(results[2].Text, "original address");
        StringAssert.Contains(AgentNotifier.Describe(Record()), "set by its rule");
    }

    [DataTestMethod]
    [DataRow("hw_locked", "Use '02' as the first octet. (ERR_HW_LOCKED)", "starts with 02")]
    [DataRow("hw_locked", "Device rejected it. (ERR_HW_LOCKED)", "blocks address changes")]
    [DataRow("hw_locked", "The network adapter did not apply 4C-02-54-6F-3B-6D. (ERR_HW_LOCKED)", "blocks address changes")]
    [DataRow("not_applied", "Windows random hardware addresses are enabled", "Windows is choosing random")]
    [DataRow("not_applied", "Verification failed.", "driver kept a different address")]
    [DataRow("access_denied", "", "administrator")]
    [DataRow("timeout", "", "restart")]
    [DataRow("failed", "", "Change history")]
    [DataRow("rolled_back", "", "connection stopped working")]
    [DataRow("rollback_unconfirmed", "", "couldn't confirm")]
    [DataRow("unconfirmed", "", "couldn't confirm")]
    public void GivesAPlainReasonWithoutRawCodes(string code, string message, string expected)
    {
        var row = Record(1, "schedule", false);
        row.Code = code;
        row.Message = message;
        var text = new AgentNotifier(Start).Collect(new[] { row }, NotificationLevel.ErrorsOnly, Start.AddSeconds(2)).Single().Text;
        StringAssert.Contains(text, "Wi-Fi");
        StringAssert.Contains(text, expected);
        Assert.IsFalse(text.Contains("ERR_"));
    }

    [TestMethod]
    public void BurstSummaryUsesTheNextAvailableSlotAndLinksToLastSuppressedRecord()
    {
        var notifier = new AgentNotifier(Start);
        var records = Enumerable.Range(1, 8).Reverse().Select(i => Record(i)).ToArray();
        var sent = Start.AddSeconds(10);
        Assert.AreEqual(3, notifier.Collect(records, NotificationLevel.All, sent).Count);
        Assert.AreEqual(0, notifier.Collect(records, NotificationLevel.All, sent.AddSeconds(59)).Count);
        var more = new[] { Record(73), Record(72), Record(71) };
        var results = notifier.Collect(more, NotificationLevel.All, sent.AddSeconds(64));
        Assert.AreEqual(3, results.Count);
        Assert.AreEqual("5 more changes. Open Change history.", results[0].Text);
        Assert.AreSame(records[0], results[0].Record);
        var summary = notifier.Collect(Array.Empty<ChangeRecord>(), NotificationLevel.All, sent.AddSeconds(124)).Single();
        Assert.AreEqual("1 more change. Open Change history.", summary.Text);
        Assert.AreSame(more[0], summary.Record);
        Assert.AreEqual(0, notifier.Collect(more, NotificationLevel.All, sent.AddMinutes(4)).Count);
    }

    [TestMethod]
    public void MutingDropsPendingSummaryAndTheLimitUsesARollingMinute()
    {
        var notifier = new AgentNotifier(Start);
        foreach (var second in new[] { 1, 31, 59 })
            Assert.AreEqual(1, notifier.Collect(new[] { Record(second) }, NotificationLevel.All, Start.AddSeconds(second)).Count);
        Assert.AreEqual(0, notifier.Collect(new[] { Record(60) }, NotificationLevel.All, Start.AddSeconds(60)).Count);
        Assert.AreEqual(0, notifier.Collect(Array.Empty<ChangeRecord>(), NotificationLevel.Off, Start.AddSeconds(61)).Count);
        Assert.AreEqual(1, notifier.Collect(new[] { Record(63), Record(62) }, NotificationLevel.All, Start.AddSeconds(63)).Count);
    }
}
