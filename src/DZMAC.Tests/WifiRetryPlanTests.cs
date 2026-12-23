using Dzmac.Core;
using Dzmac.Core.Automation;

namespace Dzmac.Tests;

[TestClass]
public class WifiRetryPlanTests
{
    private static MacOperationResult Refusal(string address = "AC11223344FF") => new MacOperationResult
    {
        Code = MacResultCodes.HardwareLocked, Requested = new MacAddress(address), RefusalKind = AdapterKind.WiFi
    };

    [TestMethod]
    public void OnlyTheTwoDriverRefusalsOfferRetry()
    {
        var result = Refusal();
        var codes = typeof(MacResultCodes).GetFields().Select(field => (string)field.GetRawConstantValue()!)
            .Concat(new[] { "rolled_back", "rollback_unconfirmed", "", "unknown" });
        foreach (var code in codes)
        {
            result.Code = code;
            result.Success = false;
            var expected = code is MacResultCodes.HardwareLocked or MacResultCodes.NotApplied;
            Assert.AreEqual(expected, WifiRetryPlan.Create(result) is not null, code);
            result.Success = true;
            Assert.IsNull(WifiRetryPlan.Create(result), code);
        }
    }

    [TestMethod]
    public void OnlyConfirmedWifiOffersRetry()
    {
        var result = Refusal();
        foreach (AdapterKind kind in Enum.GetValues(typeof(AdapterKind)))
        {
            result.RefusalKind = kind;
            Assert.AreEqual(kind == AdapterKind.WiFi, WifiRetryPlan.Create(result) is not null, kind.ToString());
        }
        result.RefusalKind = null;
        Assert.IsNull(WifiRetryPlan.Create(result));
    }

    [TestMethod]
    public void NoRetryIsOfferedOnceTheAdapterIgnoredAPrivateAddress()
    {
        var result = Refusal();
        result.IgnoredLocalAddress = true;
        Assert.IsNull(WifiRetryPlan.Create(result));
    }

    [TestMethod]
    [DoNotParallelize]
    public void OnlyARefusedPrivateAddressOnTheSameAdapterStopsTheAdvice()
    {
        const string id = "{21CC0D0C-6DE9-4670-8EA7-3562A091C20B}";
        var previous = ChangeHistory.Folder;
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        void Add(string requested, string code, bool success = false, string adapter = id, string action = "change")
            => ChangeHistory.Append(new ChangeRecord { ConfigId = adapter, Requested = requested, Code = code, Success = success, Action = action });
        try
        {
            ChangeHistory.Folder = folder;
            Assert.IsFalse(AdapterCapabilities.IgnoredLocalAddress(id));
            Add("4C-A9-54-6F-3B-6D", "hw_locked");
            Add("02-4F-4D-41-43-01", "timeout");
            Add("02-4F-4D-41-43-01", "hw_locked", adapter: Guid.NewGuid().ToString("B"));
            Add("4C-A9-54-9C-79-DF", "ok", success: true, action: "restore");
            Assert.IsFalse(AdapterCapabilities.IgnoredLocalAddress(id));
            Add("02-4F-4D-41-43-01", "hw_locked");
            Assert.IsTrue(AdapterCapabilities.IgnoredLocalAddress(id.ToLowerInvariant()));
            // It worked at some point, so the refusal says little about the driver.
            Add("06-4F-4D-41-43-01", "ok", success: true);
            Assert.IsFalse(AdapterCapabilities.IgnoredLocalAddress(id));
        }
        finally
        {
            ChangeHistory.Folder = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void EveryOctetUsesTheSameSuffixAndPrivateUnicastNeverOffersAnotherRetry()
    {
        for (int octet = 0; octet <= 255; octet++)
        {
            var result = Refusal($"{octet:X2}:AB:CD:00:11:FF");
            var retry = WifiRetryPlan.Create(result);
            if ((octet & 3) == 2)
            {
                Assert.IsNull(retry, result.Requested!.ToString());
                continue;
            }
            Assert.IsNotNull(retry);
            Assert.AreSame(result.Requested, retry.Requested);
            Assert.AreEqual("02ABCD0011FF", retry.Target.ToString());
            result.Requested = retry.Target;
            Assert.IsNull(WifiRetryPlan.Create(result));
        }
        var missing = Refusal();
        missing.Requested = null;
        Assert.IsNull(WifiRetryPlan.Create(missing));
    }

    [TestMethod]
    public void RetryPreservesTheOperationOptionsAndDoesNotTryOtherAddresses()
    {
        foreach (var restart in new[] { true, false })
        foreach (var persistent in new[] { true, false })
        {
            var options = new MacChangeOptions
            {
                Restart = restart, Persistent = persistent, AllowPrefixRetry = true, Source = "preset", Action = "preset"
            };
            var retry = WifiRetryPlan.RetryOptions(options);
            Assert.AreEqual(restart, retry.Restart);
            Assert.AreEqual(persistent, retry.Persistent);
            Assert.AreEqual(options.Source, retry.Source);
            Assert.AreEqual(options.Action, retry.Action);
            Assert.IsFalse(retry.AllowPrefixRetry);
            Assert.IsTrue(options.AllowPrefixRetry);
        }
    }

    [TestMethod]
    public void ChangesRequireTheDisplayedConnectionAndLiveAddress()
    {
        var live = new MacAddress("021122334455");
        bool Matches(string? id = "abc", string shown = "02-11-22-33-44-55", bool enabled = true,
            bool configurable = true, bool disabled = false)
            => DesktopChangeTarget.Matches("ABC", id, shown, live, enabled, configurable, disabled);
        Assert.IsTrue(Matches());
        Assert.IsTrue(Matches(shown: "02:11:22:33:44:55"));
        Assert.IsFalse(Matches("other"));
        Assert.IsFalse(Matches(null));
        Assert.IsFalse(Matches(shown: "invalid"));
        Assert.IsFalse(Matches(shown: "02-11-22-33-44-66"));
        Assert.IsFalse(Matches(enabled: false));
        Assert.IsFalse(Matches(configurable: false));
        Assert.IsFalse(Matches(disabled: true));
        Assert.IsFalse(DesktopChangeTarget.Matches("", "", live.ToString(), live, true, true, false));
        Assert.IsFalse(DesktopChangeTarget.Matches("a", "a", live.ToString(), null, true, true, false));
        Assert.IsFalse(DesktopChangeTarget.Matches("a", "a", "000000000000", NetworkAdapter.UnknownMacAddress, true, true, false));
    }
}
