using Dzmac.Core.Presets;

namespace Dzmac.Tests;

[TestClass]
public class PresetOpenLaunchTests
{
    [TestMethod]
    public void AcceptsLegacySwitchAndPositionalPathWithSpaces()
    {
        const string file = "Lab preset.TPF";
        Assert.IsTrue(Dzmac.Program.TryGetGuiLaunch(new[] { "-O", file }, out var switched));
        Assert.IsTrue(Dzmac.Program.TryGetGuiLaunch(new[] { file }, out var positional));
        Assert.AreEqual(Path.GetFullPath(file), switched);
        Assert.AreEqual(switched, positional);
        Assert.AreEqual("\"C:\\Program Files\\OpenMAC\\OpenMAC.exe\" -o \"%1\"",
            TpfFileAssociationService.BuildOpenCommand(@"C:\Program Files\OpenMAC\OpenMAC.exe"));
    }

    [TestMethod]
    public void LeavesOrdinaryCliArgumentsToTheCli()
    {
        Assert.IsFalse(Dzmac.Program.TryGetGuiLaunch(new[] { "-list" }, out _));
        Assert.IsFalse(Dzmac.Program.TryGetGuiLaunch(new[] { "-o" }, out _));
        Assert.IsFalse(Dzmac.Program.TryGetGuiLaunch(new[] { "-o", "legacy.cpf" }, out _));
        Assert.IsFalse(Dzmac.Program.TryGetGuiLaunch(new[] { "-n", "Wi-Fi", "-p", "Office" }, out _));
        Assert.IsTrue(Dzmac.Program.TryGetGuiLaunch(Array.Empty<string>(), out var launch));
        Assert.IsNull(launch);
    }
}
