using System.Text;
using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests;

[TestClass]
public class HistoryTests
{
    private const string Header = "time,connection,action,source,previous,requested,live,success,code,message\r\n";
    private static ChangeRecord Row(string source = "gui", string name = "Wi-Fi") => new ChangeRecord
    {
        Time = new DateTime(2026, 2, 1, 16, 3, 2, DateTimeKind.Utc), Connection = name, Source = source, Action = "change",
        Previous = "00-11-22-33-44-55", Requested = "02-12-34-56-78-90", Live = "06-12-34-56-78-90",
        Success = true, Code = "ok", Message = "A different prefix worked."
    };

    private static byte[] Export(params ChangeRecord[] rows)
    {
        using var output = new MemoryStream();
        HistoryCsv.Write(output, rows);
        return output.ToArray();
    }

    [TestMethod]
    public void EmptyHistoryHasNoNamesAndExportsOnlyTheBomAndHeader()
    {
        var empty = Array.Empty<ChangeRecord>();
        Assert.AreEqual(0, HistoryFilter.Adapters(empty).Length);
        Assert.AreEqual(0, HistoryFilter.Apply(empty, null, "Everything", false, "").Length);
        CollectionAssert.AreEqual(new byte[] { 239, 187, 191 }.Concat(Encoding.UTF8.GetBytes(Header)).ToArray(), Export());
    }

    [TestMethod]
    public void SourceAndUndoViewsRetainTheActualInitiatorAndOrder()
    {
        var sources = new[] { "gui", "cli", "rule", "schedule", "tray", "preset" };
        var rows = sources.Select(s => Row(s)).ToArray();
        rows[4].Action = "undo";
        CollectionAssert.AreEqual(new[] { "Everything", "You", "Command line", "Rules", "Schedules", "Tray", "Presets", "Undo" },
            HistoryFilter.Sources);
        for (var i = 0; i < rows.Length; i++)
            Assert.AreSame(rows[i], HistoryFilter.Apply(rows, null, HistoryFilter.Sources[i + 1], false, "").Single());
        Assert.AreSame(rows[4], HistoryFilter.Apply(rows, null, "Undo", false, "").Single());
        CollectionAssert.AreEqual(rows, HistoryFilter.Apply(rows, null, "Everything", false, "  "));
        Assert.AreEqual("custom", HistoryFilter.Source("custom"));
    }

    [TestMethod]
    public void FiltersCombineAndExportOnlyVisibleRows()
    {
        var failed = Row("rule");
        failed.Success = false;
        failed.Message = "The adapter refused the address.";
        var rows = new[] { Row("cli", "Ethernet"), Row("rule", "wi-fi"), failed, Row("rule", "") };
        CollectionAssert.AreEqual(new[] { "Ethernet", "wi-fi" }, HistoryFilter.Adapters(rows));
        var shown = HistoryFilter.Apply(rows, "WI-FI", "Rules", true, " REFUSED ");
        Assert.AreSame(failed, shown.Single());
        Assert.AreEqual(0, HistoryFilter.Apply(rows, "Ethernet", "Rules", true, "").Length);
        Assert.AreEqual(0, HistoryFilter.Apply(rows, null, "You", true, "").Length);
        var csv = Encoding.UTF8.GetString(Export(shown));
        StringAssert.EndsWith(csv, ",false,ok,The adapter refused the address.\r\n");
        Assert.IsFalse(csv.Contains("prefix"));
    }

    [TestMethod]
    public void SearchFindsDisplayedAndRawTextIncludingDetails()
    {
        var row = Row("cli");
        foreach (var query in new[] { "2026", "WI-FI", "CHANGE", "00-11", "02-12", "06-12", "Succeeded", "command line",
            "cli", "ok", "different PREFIX" })
            Assert.AreSame(row, HistoryFilter.Apply(new[] { row }, null, "Everything", false, query).Single(), query);
        Assert.AreEqual(0, HistoryFilter.Apply(new[] { row }, null, "Everything", false, "missing").Length);
    }

    [DataTestMethod]
    [DataRow("rollback", true, "ok", "Rolled back", true)]
    [DataRow("rollback", false, "failed", "Rollback failed", true)]
    [DataRow("change", false, "rolled_back", "Rolled back", true)]
    [DataRow("change", false, "rollback_unconfirmed", "Undo unconfirmed", true)]
    [DataRow("random", false, "hw_locked", "Failed", true)]
    [DataRow("restore", true, "unconfirmed", "Unconfirmed", true)]
    [DataRow("restore", true, "pending_restart", "Pending restart", false)]
    [DataRow("undo", true, "ok", "Succeeded", false)]
    public void ProblemsIncludeTheHelpersSuccessfulRecovery(string action, bool success, string code, string text, bool problem)
    {
        var row = new ChangeRecord { Action = action, Success = success, Code = code };
        Assert.AreEqual(text, HistoryFilter.Result(row));
        Assert.AreEqual(problem, HistoryFilter.Apply(new[] { row }, null, "Everything", true, "").Any());
    }

    [TestMethod]
    public void CsvPreservesUtcFractionCommasQuotesNewlinesAndUnicode()
    {
        var row = Row("cli", "Caf\u00e9, \"A\"");
        row.Time = row.Time.AddTicks(132);
        row.Message = "one\r\ntwo,\n\"three\"\rfour";
        row.Live = null;
        Assert.AreEqual("\uFEFF" + Header + "2026-02-01T16:03:02.0000132Z,\"Caf\u00e9, \"\"A\"\"\",change,cli," +
            "00-11-22-33-44-55,02-12-34-56-78-90,,true,ok,\"one\r\ntwo,\n\"\"three\"\"\rfour\"\r\n",
            Encoding.UTF8.GetString(Export(row)));
    }

    [TestMethod]
    public void EveryTextColumnProtectsFormulasBeforeCsvQuoting()
    {
        var row = new ChangeRecord
        {
            Connection = "=a", Action = "+a", Source = "-a", Previous = "@a", Requested = "\ta",
            Live = "\ra", Code = "=x,\"y\"", Message = "+SUM(1,2)"
        };
        StringAssert.EndsWith(Encoding.UTF8.GetString(Export(row)),
            ",'=a,'+a,'-a,'@a,'\ta,\"'\ra\",false,\"'=x,\"\"y\"\"\",\"'+SUM(1,2)\"\r\n");
        row.Message = "Keep + and = inside";
        StringAssert.EndsWith(Encoding.UTF8.GetString(Export(row)), ",Keep + and = inside\r\n");
    }
}
