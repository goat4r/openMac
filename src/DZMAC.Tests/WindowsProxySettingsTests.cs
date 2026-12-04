using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class WindowsProxySettingsTests
{
    [TestMethod]
    public void PrepareChange_EnablingAndDisablingPreserveAutomaticConfiguration()
    {
        var current = new WindowsProxySettings.Snapshot(1 | 4 | 8, "old.example:80");
        var enabled = WindowsProxySettings.PrepareChange(current, true, "[2001:db8::1]:8080");
        Assert.IsTrue(enabled.Enabled);
        Assert.IsTrue(enabled.HasAutomaticScript);
        Assert.IsTrue(enabled.UsesAutoDetection);
        Assert.AreEqual("[2001:db8::1]:8080", enabled.Server);

        var disabled = WindowsProxySettings.PrepareChange(enabled, false, "unsaved.example:3128");
        Assert.AreEqual(current.Flags, disabled.Flags);
        Assert.AreEqual(enabled.Server, disabled.Server);
    }

    [TestMethod]
    public void PrepareChange_PreservesAnExistingProtocolSpecificProxyList()
    {
        const string windowsProxyList = "http=proxy.example:8080;https=proxy.example:8443";
        var current = new WindowsProxySettings.Snapshot(2, windowsProxyList);
        var unchanged = WindowsProxySettings.PrepareChange(current, true, current.Server);
        Assert.AreEqual(current.Flags, unchanged.Flags);
        Assert.AreEqual(windowsProxyList, unchanged.Server);

        var disabled = WindowsProxySettings.PrepareChange(current, false, string.Empty);
        Assert.AreEqual(1u, disabled.Flags);
        Assert.AreEqual(windowsProxyList, disabled.Server);
    }

    [TestMethod]
    public void FormatPresetEndpoint_BracketsBareIpv6()
    {
        Assert.AreEqual("[2001:db8::1]:8080", WindowsProxySettings.FormatPresetEndpoint("2001:db8::1", 8080));
        Assert.AreEqual("[2001:db8::1]:8080", WindowsProxySettings.FormatPresetEndpoint("[2001:db8::1]", 8080));
        Assert.AreEqual("proxy.example:8080", WindowsProxySettings.FormatPresetEndpoint("proxy.example", 8080));
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("proxy.example")]
    [DataRow("proxy.example:0")]
    [DataRow("proxy.example:65536")]
    [DataRow("http://proxy.example:8080")]
    [DataRow("user@proxy.example:8080")]
    [DataRow("2001:db8::1:8080")]
    public void PrepareChange_RejectsInvalidEndpointBeforeAnyWindowsChange(string value)
    {
        var current = new WindowsProxySettings.Snapshot(1, string.Empty);
        Assert.ThrowsException<InvalidDataException>(() => WindowsProxySettings.PrepareChange(current, true, value));
    }
}
