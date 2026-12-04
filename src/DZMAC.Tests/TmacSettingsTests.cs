using System.Text;
using Dzmac.Core;

namespace Dzmac.Tests;

[TestClass]
public class TmacSettingsTests
{
    [TestMethod]
    public void NewPreferencesUseTheNativeFirstRunFlagsAndSchedule()
    {
        var legacy = Dzmac.Properties.Settings.Default;
        foreach (var name in new[] { "CheckForUpdatesAtStartup", "ShowNotificationAreaIcon", "ShowTrayTraffic", "ShowSpeedInKBytesPerSec" })
        {
            Assert.IsTrue(bool.Parse((string)legacy.Properties[name].DefaultValue), name);
        }
        var before = DateTime.Now.AddSeconds(-1);
        var settings = new TmacSettings(true, true, true, true, true);
        using var output = new MemoryStream();
        settings.Write(output);
        var bytes = output.ToArray();
        CollectionAssert.AreEqual(new byte[] { 2, 1, 1, 1, 1, 1, 1 }, bytes.Take(7).ToArray());
        Assert.AreEqual(40179d, BitConverter.ToDouble(bytes, 7));
        var due = DateTime.FromOADate(BitConverter.ToDouble(bytes, 15));
        Assert.IsTrue(due >= before && due <= DateTime.Now.AddSeconds(1));
        Assert.AreEqual(30, (int)BitConverter.ToInt16(bytes, 23));
        var urlLength = BitConverter.ToInt32(bytes, 25);
        Assert.AreEqual(bytes.Length - 29, urlLength);
        Assert.AreEqual("http://go.technitium.com/fwlink/?id=11", Encoding.Unicode.GetString(bytes, 29, urlLength));
    }

    [DataTestMethod]
    [DataRow(1, true, false, false, true)]
    [DataRow(2, false, true, false, false)]
    [DataRow(2, true, true, true, true)]
    public void Read_MapsDisplayFlagsAndVersionOneDefault(int version, bool showTray, bool animateTray, bool showKBytes, bool expectedKBytes)
    {
        using var stream = new MemoryStream(CreateSettings(version, showTray, animateTray, showKBytes));
        var preferences = TmacSettings.Read(stream);
        Assert.IsTrue(preferences.AutomaticUpdatesEnabled);
        Assert.IsFalse(preferences.CheckFileAssociation);
        Assert.AreEqual(showTray, preferences.ShowTrayIcon);
        Assert.AreEqual(animateTray, preferences.AnimateTrayIcon);
        Assert.AreEqual(expectedKBytes, preferences.ShowSpeedInKBytes);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void Read_RejectsMalformedSettingsBeforeReturningPreferences()
    {
        var original = CreateSettings(2, true, false, false);
        using var truncated = new MemoryStream(original, 0, original.Length - 1);
        Assert.ThrowsException<InvalidDataException>(() => TmacSettings.Read(truncated));

        original[6] = 2;
        using var badUpdater = new MemoryStream(original);
        Assert.ThrowsException<InvalidDataException>(() => TmacSettings.Read(badUpdater));
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void Read_NormalizesNonzeroNativePreferenceBytesOnSave(int version)
    {
        var flags = new byte[] { 0x02, 0x00, 0x7f, 0x80, 0xff };
        var original = CreateSettings(version, false, true, true);
        var count = version == 1 ? 4 : 5;
        Array.Copy(flags, 0, original, 1, count);
        using var source = new MemoryStream(original);
        var preferences = TmacSettings.Read(source);
        Assert.IsTrue(preferences.AutomaticUpdatesEnabled);
        Assert.IsFalse(preferences.ShowTrayIcon);
        Assert.IsTrue(preferences.AnimateTrayIcon);
        Assert.IsTrue(preferences.CheckFileAssociation);
        Assert.IsTrue(preferences.ShowSpeedInKBytes);
        using var saved = new MemoryStream();
        preferences.Write(saved);
        var expected = new byte[] { 2, 1, 0, 1, 1, 1 }.Concat(original.Skip(1 + count)).ToArray();
        CollectionAssert.AreEqual(expected, saved.ToArray());
    }

    [TestMethod]
    public void Save_RoundTripsVersionTwoAndChangesOnlyPreferenceFlags()
    {
        var path = Path.Combine(Path.GetTempPath(), "openmac-settings-" + Guid.NewGuid().ToString("N") + ".set");
        var original = CreateSettings(2, true, false, false);
        using var source = new MemoryStream(original);
        var imported = TmacSettings.Read(source);
        try
        {
            imported.Save(path);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));

            imported.WithPreferences(false, false, true, true, true).Save(path);
            var expected = (byte[])original.Clone();
            for (var i = 1; i <= 5; i++)
            {
                expected[i] ^= 1;
            }

            CollectionAssert.AreEqual(expected, File.ReadAllBytes(path));
            var reopened = TmacSettings.Load(path);
            Assert.IsFalse(reopened.AutomaticUpdatesEnabled);
            Assert.IsFalse(reopened.ShowTrayIcon);
            Assert.IsTrue(reopened.AnimateTrayIcon);
            Assert.IsTrue(reopened.CheckFileAssociation);
            Assert.IsTrue(reopened.ShowSpeedInKBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Write_UpgradesVersionOneWithoutChangingUpdaterBytes()
    {
        var original = CreateSettings(1, false, true, false);
        using var source = new MemoryStream(original);
        using var output = new MemoryStream();
        TmacSettings.Read(source).Write(output);
        CollectionAssert.AreEqual(CreateSettings(2, false, true, true), output.ToArray());
    }

    [TestMethod]
    public void UpdateScheduleUsesSavedDueDateAndInterval()
    {
        var due = new DateTime(2026, 12, 1, 18, 30, 0);
        var original = CreateSettings(2, false, false, false, due.ToOADate(), 12);
        using var source = new MemoryStream(original);
        var saved = TmacSettings.Read(source);
        Assert.IsFalse(saved.IsAutomaticUpdateDue(due.AddSeconds(-1)));
        Assert.IsTrue(saved.IsAutomaticUpdateDue(due));
        Assert.IsFalse(saved.WithPreferences(false, false, false, false, false).IsAutomaticUpdateDue(due));

        var completedAt = due.AddMinutes(2);
        var next = completedAt.AddDays(12);
        using var output = new MemoryStream();
        saved.WithNextUpdateCheck(completedAt).Write(output);
        CollectionAssert.AreEqual(CreateSettings(2, false, false, false, next.ToOADate(), 12), output.ToArray());
        output.Position = 0;
        var reloaded = TmacSettings.Read(output);
        Assert.IsFalse(reloaded.IsAutomaticUpdateDue(next.AddSeconds(-1)));
        Assert.IsTrue(reloaded.IsAutomaticUpdateDue(next));
        Assert.IsTrue(saved.IsAutomaticUpdateDue(next.AddSeconds(-1)));
    }

    private static byte[] CreateSettings(int version, bool showTray, bool animateTray, bool showKBytes, double nextCheck = 46281.0,
        short interval = 30)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)version);
        writer.Write(true);
        writer.Write(showTray);
        writer.Write(animateTray);
        writer.Write(false);
        if (version == 2)
        {
            writer.Write(showKBytes);
        }

        writer.Write((byte)1);
        writer.Write(40179.0);
        writer.Write(nextCheck);
        writer.Write(interval);
        var url = Encoding.Unicode.GetBytes("https://example.test/");
        writer.Write(url.Length);
        writer.Write(url);
        return stream.ToArray();
    }
}
