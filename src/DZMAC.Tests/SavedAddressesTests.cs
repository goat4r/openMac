using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class SavedAddressesTests
{
    private const string Mac = "02-11-22-AA-BB-CC";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string FileName => Path.Combine(_folder, "saved-addresses.json");

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [TestMethod]
    public void RoundTripRenameAndDeletePreserveTheSelectedAddressAndLeaveNoTempFiles()
    {
        var store = new SavedAddresses(FileName);
        Assert.IsFalse(store.Load());
        Assert.IsFalse(Directory.Exists(_folder));
        store.Add("   Console clone   ", "02:11:22:aa:bb:cc");
        store.Add("Café", "001122334455");
        var copy = new SavedAddresses(FileName);
        Assert.IsFalse(copy.Load());
        Assert.AreEqual(2, copy.Entries.Count);
        Assert.AreEqual("Console clone", copy.Entries[0].Name);
        Assert.AreEqual(Mac, copy.Entries[0].Address);
        Assert.AreEqual("Café", copy.Entries[1].Name);
        copy.Rename(1, "CAFÉ");
        Assert.AreEqual("CAFÉ", copy.Entries[1].Name);
        copy.Delete(0);
        Assert.IsFalse(store.Load());
        Assert.AreEqual("CAFÉ", store.Entries.Single().Name);
        Assert.AreEqual("00-11-22-33-44-55", store.Entries.Single().Address);
        store.Delete(0);
        Assert.IsFalse(copy.Load());
        Assert.AreEqual(0, copy.Entries.Count);
        CollectionAssert.AreEqual(new[] { FileName }, Directory.GetFiles(_folder));
    }

    [TestMethod]
    public void TrimmedNamesAreUniqueIgnoringCaseAndRejectedEditsKeepOriginalData()
    {
        var store = new SavedAddresses(FileName);
        store.Add("A", Mac);
        store.Add(new string('b', 40), Mac);
        var original = File.ReadAllText(FileName);
        foreach (var name in new[] { "", "  ", "two\nlines", new string('x', 41), " a " })
        {
            Assert.ThrowsException<FormatException>(() => store.Add(name, Mac));
            Assert.ThrowsException<FormatException>(() => store.Rename(1, name));
        }
        Assert.AreEqual(2, store.Entries.Count);
        Assert.AreEqual(original, File.ReadAllText(FileName));
    }

    [TestMethod]
    public void RejectsIncompleteMalformedMulticastBroadcastAndPlaceholderAddresses()
    {
        var store = new SavedAddresses(FileName);
        foreach (var invalid in new[] { "", "-----", "00-11", "00-11-22-33-44-5G", "00-11-22-33-44-555",
            "02-112-233-4455", "02:11-22-33-44-55", "000000000000", "01-00-5E-00-00-01", "FF:FF:FF:FF:FF:FF" })
        {
            Assert.ThrowsException<FormatException>(() => store.Add("Test", invalid), invalid);
        }
        Assert.IsFalse(File.Exists(FileName));
        Assert.AreEqual(0, store.Entries.Count);
    }

    [TestMethod]
    public void AtFiftyOnlyAddIsBlocked()
    {
        var store = new SavedAddresses(FileName);
        for (int i = 1; i <= 50; i++) store.Add("Entry " + i, Mac);
        Assert.ThrowsException<FormatException>(() => store.Add("Extra", Mac));
        store.Rename(49, "Last");
        Assert.IsFalse(store.Load());
        Assert.AreEqual("Last", store.Entries.Last().Name);
        store.Delete(0);
        store.Add("Extra", Mac);
        Assert.IsFalse(store.Load());
        Assert.AreEqual(50, store.Entries.Count);
    }

    [TestMethod]
    public void DamagedDataIsReportedOnceAndPreservedWhenEditingResumes()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FileName, "{bad");
        var store = new SavedAddresses(FileName);
        Assert.IsTrue(store.Load());
        Assert.IsFalse(store.Load());
        Assert.AreEqual(0, store.Entries.Count);
        Assert.AreEqual("{bad", File.ReadAllText(FileName));
        store.Add("Replacement", Mac);
        Assert.AreEqual("{bad", File.ReadAllText(FileName + ".bak"));
        Assert.IsFalse(store.Load());
        Assert.AreEqual(Mac, store.Entries.Single().Address);
        File.WriteAllText(FileName, new string('x', 65537));
        Assert.IsTrue(store.Load());
        Assert.IsFalse(store.Load());
    }

    [TestMethod]
    public void DamagedEntriesAreSkippedAndExternalFilesCannotExceedTheLimit()
    {
        Directory.CreateDirectory(_folder);
        var entries = Enumerable.Range(1, 51).Select(i => $"{{\"Name\":\"Test {i}\",\"Address\":\"{Mac}\"}}");
        File.WriteAllText(FileName, "[null,{}, {\"Name\":\"Bad\",\"Address\":\"invalid\"}," +
            string.Join(",", entries.Take(1).Concat(entries)) + "]");
        var store = new SavedAddresses(FileName);
        Assert.IsTrue(store.Load());
        Assert.AreEqual(50, store.Entries.Count);
        Assert.AreEqual("Test 50", store.Entries.Last().Name);
    }

    [TestMethod]
    public void FailedReplacementLeavesOldContentsOnDiskAndInMemory()
    {
        var store = new SavedAddresses(FileName);
        store.Add("Before", Mac);
        using (File.Open(FileName, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsException<IOException>(() => store.Rename(0, "After"));
        Assert.AreEqual("Before", store.Entries.Single().Name);
        Assert.IsFalse(store.Load());
        Assert.AreEqual("Before", store.Entries.Single().Name);
        CollectionAssert.AreEqual(new[] { FileName }, Directory.GetFiles(_folder));
    }
}
