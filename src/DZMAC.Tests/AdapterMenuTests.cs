using Dzmac.Cli.Commands;
using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class AdapterMenuTests
{
    private const string Id = "abcdef12-3412-3412-3412-123456abcdef";
    private readonly MacAddress _current = new MacAddress("020304050607");
    private readonly MacAddress _factory = new MacAddress("00112233AAFF");

    [TestMethod]
    public void CommandQuotesOnlyTheCanonicalGuidAndUsesTheCurrentAddress()
    {
        var menu = new AdapterMenu(Id, _current, _factory, false, true);
        Assert.AreEqual("02-03-04-05-06-07", menu.Current);
        Assert.AreEqual("00-11-22-33-AA-FF", menu.Factory);
        Assert.AreEqual("omac set \"{ABCDEF12-3412-3412-3412-123456ABCDEF}\" 02-03-04-05-06-07", menu.Command);
        Assert.IsTrue(menu.CanOpenAutomation);
        var args = new CommandArgs(menu.Command!.Split(' ').Skip(1).Select(s => s.Trim('"')).ToArray());
        Assert.IsTrue(CommandRouter.IsCommand(args.Verb));
        args.Validate("set <connection> <mac>");
        Assert.AreEqual(Guid.Parse(Id), Guid.Parse(args.Positionals[0]));
        Assert.AreEqual(_current, new MacAddress(args.Positionals[1]));
    }

    [TestMethod]
    public void MissingAddressesDisabledAndInspectionOnlyNeverMakeAnInvalidCommand()
    {
        var noFactory = new AdapterMenu(Id, _current, null, false, true);
        Assert.IsNull(noFactory.Factory);
        Assert.IsNotNull(noFactory.Command);
        var inspection = new AdapterMenu(Id, _current, _factory, true, true);
        Assert.IsNull(inspection.Factory);
        foreach (var menu in new[]
        {
            inspection, new AdapterMenu(Id, _current, _factory, false, false),
            new AdapterMenu(Id, null, _factory, false, true),
            new AdapterMenu(Id, NetworkAdapter.UnknownMacAddress, null, false, true),
            new AdapterMenu(Id, new MacAddress("010203040506"), null, false, true)
        })
        {
            Assert.IsNull(menu.Current);
            Assert.IsNull(menu.Command);
            Assert.IsFalse(menu.CanOpenAutomation);
        }
        var invalidId = new AdapterMenu("Network \" & extra", _current, _factory, false, true);
        Assert.IsNotNull(invalidId.Current);
        Assert.IsNull(invalidId.Command);
        Assert.IsFalse(invalidId.CanOpenAutomation);
    }
}
