using System.Drawing;
using System.Windows.Forms;
using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class DriverVerdictTests
{
    [TestMethod]
    public void EverySupportLevelAndAdapterKindGetsASingleShortLine()
    {
        Assert.IsNull(DriverVerdict.From(null));
        foreach (AdapterKind kind in Enum.GetValues(typeof(AdapterKind)))
        foreach (MacChangeSupport support in Enum.GetValues(typeof(MacChangeSupport)))
        {
            var verdict = DriverVerdict.From(new AdapterCapability { Kind = kind, Support = support })!;
            Assert.IsFalse(string.IsNullOrWhiteSpace(verdict.Label));
            Assert.IsFalse(verdict.Label.Contains("\n"));
            Assert.IsTrue(verdict.Explanation.Length > verdict.Label.Length);
            using var font = new Font("Microsoft Sans Serif", 11, GraphicsUnit.Pixel);
            var size = TextRenderer.MeasureText(verdict.Label, font);
            Assert.IsTrue(size.Width <= 108 && size.Height <= 20, verdict.Label + " " + size);
        }
    }

    [TestMethod]
    public void AdviceDistinguishesDriverEvidenceFromUnknownSupport()
    {
        DriverVerdict Check(AdapterCapabilities.ProbeInput input) => DriverVerdict.From(AdapterCapabilities.Evaluate(input))!;
        Assert.AreEqual("Usually works", Check(new() { EarlierSuccess = true }).Label);
        Assert.AreEqual("Likely to work", Check(new() { IfType = 6 }).Label);
        Assert.AreEqual("Support unknown", Check(new() { Description = "Bluetooth" }).Label);
        Assert.AreEqual("Support unknown", Check(new() { Description = "Virtual" }).Label);
        StringAssert.Contains(Check(new() { EarlierRefusal = true }).Explanation, "earlier");
        StringAssert.Contains(Check(new() { IfType = 243 }).Explanation, "modem");
        StringAssert.Contains(Check(new() { Description = "Network bridge" }).Explanation, "bridge");
        StringAssert.Contains(Check(new() { Description = "Wi-Fi Direct" }).Explanation, "Select the Wi-Fi");
        StringAssert.Contains(Check(new() { Description = "Kernel Debug" }).Explanation, "debugging");
    }

    [TestMethod]
    public void WifiMentionsIntelOnlyWithEvidenceAndRespectsWindowsRandomization()
    {
        var input = new AdapterCapabilities.ProbeInput { IfType = 71 };
        DriverVerdict Check() => DriverVerdict.From(AdapterCapabilities.Evaluate(input))!;
        StringAssert.Contains(Check().Label, "02");
        StringAssert.Contains(Check().Explanation, "02, 06, 0A or 0E");
        input.HasNetworkAddressParameter = input.WindowsRandomAddresses = true;
        StringAssert.Contains(Check().Explanation, "usually accepts");
        StringAssert.Contains(Check().Explanation, "Windows may replace");
        input.EarlierRefusal = true;
        Assert.IsFalse(Check().Explanation.Contains("Intel"));
        input.Provider = "Intel";
        StringAssert.Contains(Check().Explanation, "Intel Wi-Fi");
        StringAssert.Contains(Check().Explanation, "already uses");
        input.WindowsRandomAddresses = false;
        StringAssert.Contains(Check().Explanation, "Random hardware addresses");
    }

    [TestMethod]
    public async Task ProbesRunOffThreadAndSharePendingAndCompletedWorkUntilRefresh()
    {
        var cache = new DriverVerdictCache();
        using var release = new ManualResetEventSlim();
        var calls = 0;
        AdapterCapability Probe()
        {
            Interlocked.Increment(ref calls);
            release.Wait(TimeSpan.FromSeconds(5));
            return new AdapterCapability { Support = MacChangeSupport.Supported };
        }
        var pending = cache.GetAsync("first", Probe);
        try
        {
            Assert.IsFalse(pending.IsCompleted);
            Assert.AreSame(pending, cache.GetAsync("FIRST", Probe));
        }
        finally { release.Set(); }
        Assert.AreEqual("Usually works", (await pending)!.Label);
        Assert.AreSame(pending, cache.GetAsync("first", Probe));
        Assert.AreEqual(1, calls);
        Assert.IsNull(await cache.GetAsync("second", () => throw new IOException()));
        Assert.IsNull(await cache.GetAsync("second", Probe));
        cache.Clear();
        Assert.AreNotSame(pending, cache.GetAsync("first", Probe));
        await cache.GetAsync("first", Probe);
        Assert.AreEqual(2, calls);
    }
}
